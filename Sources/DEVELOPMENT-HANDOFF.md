# Engineering evidence, 21-job BiS tables and handoff

2026-12-31 JST · The [current state](CURRENT-STATE.md) and [1.0 requirements](PRODUCT-REQUIREMENTS.md) now govern priorities. This ledger preserves measurements, candidate identities and historical decisions. Instructions inside older entries apply only to their original review.

- For a build, search its build ID across the ledger, including [manual checks](#manual-combat-development-checks) and [frozen verification evidence](#frozen-verification-evidence). Versions can repeat. Match the manifest, plugin, console, test filters and counts to that candidate. The `0.8.47.0` receipt uses CN `2026.11.25.0000.0000` and Dalamud API `15` (`15.0.4.2`).
- For level-specific numerical references, see [§2](#2-all-21-job-bis-numerical-specification). For prior changes, removals and client boundaries, see §§3–5.
- Record new freeze and field evidence under the appropriate version. An older pass cannot certify a later working tree or deployment.

## 1.1.0.0 Windows release · 2026-12-31 JST

Revision `639342995437337864` accepts the public 1.0.6.0 desktop and the December 30 1.1.0.0 test build. Each original updater passed 35 isolated Blue and Soil checks, including all 14 installed files and preservation of user settings. The packaged desktop passed 96 delta, 215 version, 50 offline and 154 distribution checks. Both extracted plugins loaded against the baseline and 15.0.5.0 hosts. No live gameplay or multiplayer acceptance is implied. TEA prison playback and complete pull transitions are still under review.

Windows SHA-256 `FF1B71A588665D0D306CF9F960E8E8E8180D9AFF9A7730395003E1D74B15D3D5`. Blue ZIP `E01B645CE68DC510389F0D73BE8BD788D7EAB4D66B68F93F3D447D40BC0ED056`. Soil ZIP `AA4A579756E99157FA15D8A8797D1FE5F10F68CD8772DD073272EFB7B0714A77`.


---

## 1. Local CN field review and frozen builds (2026-12-26 JST)

### Tataru Helper 1.0.6 development (2026-12-26 JST)

**Dancing Mad gear correction, local package only.** `Builds/Lan-UmadGear-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338561364927415`, Blue `f15a2909-1226-40bb-be52-0a755a07c484` and Orange `331c7b36-aa95-4256-af00-37a9a82a5656`. All three report `1.0.6.0`. ZIP SHA-256 is `505B33FF9FB0F0DF06EB588F11F03443552EC8881676FD74526B79CEC253E6A3`. Keep both room plugins from this archive together.

The [raid equipment contract](Combat/EQUIPMENT-SYNC.md#dancing-mad-practice-equipment-2026-12-26-jst) selects i790 armor and accessories, i795 weapons and 158 weapon damage for all 21 Dancing Mad jobs. Local, host, peer and bot seats use the encounter's gear in the shared job implementation. The [phase HP estimates and damage assumptions](Encounters/Umad/README.md) have been revised. Both final plugin DLLs contained byte-identical copies of the new roster (`6079585EA03F3A14D36519937A991E388FEC9518CAA9A9D6CC006F93E310E7A3`) and the unchanged i735 roster. The desktop and both plugins compiled with zero errors. Static checks covered 14 distribution files, 9 files per plugin, paired room manifests and the author notice. No tests, installation or publication. Field confirmation of the new party and boss numbers remains open.

**[DEPRECATED] Local Dancing Mad and presentation package.** `Builds/Lan-UmadScenes-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338349056695531`, Blue `4fc2f0fc-f591-4937-9999-674f44a99f14` and Orange `16f4c633-385d-4c55-98ae-9f30c8c055d5`. All three report `1.0.6.0`. ZIP SHA-256 is `1B8475DEE4DAE12BEFF9E494B3AC590823D0CDBD84374D6883CFD805F5CE6A75`. This archive incorrectly used i735 for Dancing Mad.

Includes Lan-HelloWorld. [Dancing Mad](Encounters/Umad/README.md) integrates 阪鈴's five ulab stages at `a49561a1ff2f227448b627da1c3898cf6038049d` with the existing practice controls, role ownership, host clock and shared Lv.100 combat. The P1, P2 and P4 thresholds, twin deaths and final kill use simulated party damage. HP, incoming damage and some status coefficients are i735 practice estimates. [Eden and clear presentation](Encounters/Presentation.md) records the video comparisons, model tracks, three transition windows and arena and music cues. The original journal movies cannot be started and restored through the supported practice interface. No movie is bundled. The desktop can play a selected section of a local recording. A room peer waits for host confirmation before reporting a full clear.

Blue and Orange compiled with 3 and 23 warnings respectively and zero errors. The desktop compiled without warnings or errors. All 14 outer entries matched the manifest and staging. All 9 entries per plugin matched the final descriptors and staging. Both manifests agreed on the two binary hashes and each notice included the author, revision and license. No tests, installation, publication or client changes. A full unprotected clear, two-client timing, visual appearance, audio and local video playback remain unverified.

**Local Hello World package only.** `Builds/Lan-HelloWorld-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338241151472158`, Blue `64518452-6bd2-4d35-8d83-a6145bb52a7e` and Orange `03281db6-c039-45d7-a78b-2c54b15cc87c`. All three report `1.0.6.0`. ZIP SHA-256 is `8BEF721C3406FFEDA001ABF230E6EA6B6D9F310AAB491EFD3BE5B99EE4D5CEE6`. Use both room plugins from this archive.

Includes Lan-OmegaMeteor. In all four P3 Hello World rounds, carrier turns advance by actual position, with a direct approach for 0° and 45°. Line departures use the longest planned path and can start up to 2.35s earlier. Tower positions, real contact checks and break order remain unchanged. Blue and Orange compiled with 3 and 23 warnings respectively and zero errors. The desktop compiled with zero errors. The 14 outer entries matched staging, all 9 entries in each plugin matched its manifest and the room DLL hashes agreed. No tests, installation, publication or client changes. The timing difference is derived from the schedule. No live movement was measured.

**Local Omega and meteor package only.** `Builds/Lan-OmegaMeteor-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338232974984513`, Blue `7c5c6dec-ea48-4b9c-8c08-6b352df53c6a` and Orange `9e22773b-053d-42ec-b107-8357fe361406`. All three report `1.0.6.0`. ZIP SHA-256 is `47B871F9026DC96935FA37838839F560CE3493900206B8A30B90F97A38132BA3`. Keep the paired room plugins together.

Includes Lan-Strategy. The MLM third transfer now faces the monitor half. The fourth still faces the beetle. Dragonsong P2 uses each tower's hit snapshot, balances an eligible pair of assisted outer soakers and starts the long run after the first tower resolves. The supplied offline seed `105892` illustrates the older grouping and late-soak faults. It did not run against this package. Blue and Orange compiled with 3 and 23 warnings respectively and zero errors. The desktop compiled with zero errors. All 14 outer entries matched the staged files and manifest, all 9 entries per plugin matched their descriptors and both room manifests agreed on the two DLL hashes. No tests, client changes, installation or publication. Live positioning and room timing remain unverified.

**Local strategy package only.** `Builds/Lan-Strategy-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338213652675970`, Blue `416ade07-0a4e-4dbe-9054-697aa3b442fe` and Orange `0c5195e4-fcfb-402f-87da-b08008cbd98e`. All three report `1.0.6.0`. ZIP SHA-256 is `557492CE602A6E5B8A26A096A9B3E56EAAA80A92CBCB171396A18E7B940B7568`. Use the paired room plugins from this archive.

This build carries Lan-Performance forward. It updates Dragonsong P2, P3 and P5 assignments, P6 cooldown reservations and P7 double 116, TOP P3 fixed monitors, AI defaults and the shared LB and seat protection controls. Blue and Orange builds reported 3 and 23 warnings respectively and zero errors. The desktop build reported zero errors. Verified all 14 outer entries against staged files, 9 entries in each plugin archive and both paired room manifests. No tests, installation, publication or client changes. The original intermittent Dragonsong reports lacked a specific seed. Live positioning, continuous P6–P7 survival and room synchronization remain unverified.

**Local performance package only.** `Builds/Lan-Performance-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338180773343162`, Blue `01132911-49ee-4eae-9255-e316c09c19c5` and Orange `e978b23b-010e-41f9-beab-4a2724ae7161`. All three report `1.0.6.0`. ZIP SHA-256 is `C546FFCAC3A2931242DAAE0C09C41A81AC0B5A032F5A669254FC18891F16F01D`. Keep both room plugins from this archive together.

- Includes Lan-Mechanics below. Interactive seating and roster refresh set the level cap before spawning actors, allowing the pull to adopt unchanged seats. [NPC preparation](../Native/Runtime/AnoMech/Core/Combat/CombatNpcPreparation.cs) spreads dormant job creation over waiting frames. It excludes guests and claimed seats. The original combat owner still admits and binds each source on demand.
- Each interpreter caches eight read-only rule catalogs by full request. The combat transport validates membership, proxy, generation and identifiers before reusing a binding. Stable friendly rosters avoid repeated copying. Action evaluation reuses fields only within the current row.
- `[PracticeSlowFrame]` separates plugin frame sections and reports engine time, creation requests and NPC reuse. Earlier `[CombatTick]` samples exclude initial NPC creation and do not establish performance for this build.
- Blue and Orange compiled with zero errors and three and 23 warnings respectively. Both ACT readers and the desktop compiled without warnings or errors. The 14 outer files matched staging and the manifest. Both nine-file plugin archives and both room manifests matched their expected hashes. No automated tests, live timing, installation or publication followed.

**Local mechanics package only.** `Builds/Lan-Mechanics-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338152395507882`, Blue `7565e071-9ac7-48dd-b46d-aabb64e27ca2` and Orange `d7b96ba9-4c4d-4fcd-94c1-82578e18dd95`. All three report `1.0.6.0`. ZIP SHA-256 is `B991438E1AC7A697E5B3A09396FC1500F7B349F4D5E95110FBCB3A3C2A58F31C`. Keep both room plugins from this archive together.

- Includes Lan-Healer below. [Release-time selection](Combat/SOURCE-CONFIRMED-SHIELD-FEEDBACK.md) preserves a moving ally's eligibility and isolates area status refusals per recipient. Adloquium and an immediate Deployment Tactics share the original donor and cast. The shared manual queue coalesces committed duplicates and allows up to 150 ms of timing drift past the initial unlock. The 700 ms admission window requires an available charge and no secondary cooldown. Normal recasts retain the 500 ms limit.
- Dragonsong P3 uses a three, two, three lineup in role order between the number and direction cues. Its 1.8-yalm spacing is a local positioning choice. P6 Wroth Flames uses the assigned slots for Attack1–4 and matching Bind and Ignore pairs, with pair 2 inside pair 1.
- [TOP practice](Top/INTEGRATION.md) separates the P1 and P2 omen delays from damage timing, carries retry seed policy and constrains Delta world pairs and fist colors. [P1–P5 signs](Top/AUTOMARKERS-CN.md) use the scenario assignments with or without AI movement. Live timing, icon conventions, input feel, host and guest presentation and assignment frequency remain unverified.
- Blue and Orange compiled with zero errors and three and 23 warnings respectively. Both ACT readers and the desktop compiled without warnings or errors. All 14 outer files matched the staged files and manifest. Both plugin archives matched their nine expected hashes and both room manifests named the same pair of DLL hashes. No automated tests, live checks, installation or publication followed.

**Local healer package only.** `Builds/Lan-Healer-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338124950838773`, Blue `f1fb05dc-cc75-40e7-a68a-0d0ca29f6b03` and Orange `cc52e35e-8c02-45b9-9b77-2321dfe0bc10`. All three report `1.0.6.0`. ZIP SHA-256 is `496BE88573A44EBAB304F22C1A96AD5FBDA4B1EFD410E918BAFCF2D24BF0698A`. Use this pair together for the room checks.

- Includes the Lan-Lifecycle changes below. [Shared healer rules](Combat/SOURCE-CONFIRMED-SHIELD-FEEDBACK.md) cover independent Holos and Panhaima layers, Sage base shield precedence, selected Galvanize donors and per-recipient Pepsis. [Room balances](ROOM-LOCAL-OWNERSHIP.md) withdraw conflicting predictions by original cast.
- Code inspection identified a possible party-size mismatch and a direct heal carrying a periodic tag in Pepsis. The adapter now uses confirmed recipients and direct healing inputs. The reported subsequent job lock has no live reproduction on this candidate.
- Blue and Orange compiled with zero errors and three and 23 warnings respectively. Both ACT readers and the desktop compiled without warnings or errors. All 14 outer files matched the staged files and manifest. Each plugin matched its nine expected hashes. Both room manifests named the same pair of DLL hashes. No automated tests, live checks, installation or publication followed.

**Local package only.** `Builds/Lan-Lifecycle-1.0.6-1226/Moniqi-Practice-Windows.zip` contains desktop revision `639338104704374673`, Blue `d2ffb97c-0308-4e53-94c1-eab9165aeaee` and Orange `f07fb166-0df7-4a15-927d-4e3f04c829f4`. All three report `1.0.6.0`. ZIP SHA-256 is `4DF7A333D8053AED61E502EA0BF1F41CC4085391E833130A66E79AA7E4D6F684`. Keep both room participants on this build.

- The December 24 report from 1.0.5 reached `Jint.DefaultObjectConverter.TryConvert` through `Engine.Invoke` during `RoleKilledMessage` handling and automatic application retirement. The embedded engine now calls its stored function with a JS string. A failed retirement request records its operation, stops that job model and lets actor cleanup continue. This log establishes a managed exception in the older client. It does not establish a native process crash or a reproduction in this build.
- [REMOVED] The extra gauge write after a verified session restoration. The active override now restores one same-job entry baseline and records the readbacks and queued input around delivery. A single conditional retry requires agreement on the original job. The [restoration guard](Combat/PRACTICE-JOB-NATIVE.md) remains active, including genuine context drift and unload protection. Old reports lack the differing gauge bytes, so the original last writer remains unknown.
- [Room status changes](ROOM-LOCAL-OWNERSHIP.md) cover deferred publication, source and target identity, stale lives, elapsed delivery time, retained tank stances and the visible timer hold. Lv.80 joins shared source lifetime, resistance, maximum HP, healing and barrier level selection. A room can wait for the last native input before preparing the next job. No relay service changes were made.
- When the client passes an empty target sentinel for a targeted job button, the practice input captures the existing soft or hard selection before the native call. A committed self-only release blocks a duplicate during its queue window. The prior Hypercharge to Wildfire queue rule remains in force. Old rejected inputs cannot establish the player's selection or cooldown on every press.
- Both plugin channels, both ACT readers and the desktop compiled with zero errors. Blue reported three warnings and Orange reported 23. The 14 archive entries matched both staging and the file manifest. Each nested plugin matched all nine file hashes and both room manifests named the same pair of plugin hashes. No automated tests or live runs were requested for this build. It was neither installed nor published.

### Tataru Helper 1.0.6 development (2026-12-25 JST)

**Local package only, 2026-12-25 JST.** `Builds/Lan-Controls-1.0.6-1225/Moniqi-Practice-Windows.zip` contains desktop revision `639338069036515109`, Blue `a147ea4c-2301-48cf-bced-ba143f2c1a4c` and Orange `7f22bfc6-f5bd-4274-935f-eb308df6e4d8`. All three report `1.0.6.0`. The ZIP SHA-256 is `1598CC5837F9575B0AC3F696E17850378B50CB9CF41E20EECBD9668277E3CE56`. Use both channels from this package together. The previous installation has the same display version and different room hashes.

- The regenerated job engine distinguishes legal area releases without hostile contact from actions that require a target. Empty releases pay their normal costs and recasts without attacking a placeholder. Job-specific rewards on a miss still need field comparison.
- [REMOVED] The extra Scholar bar. Place uses the native location confirmation. The local owner schedules fairy healing, including a Lv.100 guest in training. The shared release path handles interrupts, removable effects, Warden's Paean and Passage of Arms. The lowest visible eligible slot and rear cone geometry are estimates. Native pet selection, movement, stance behavior and channel visuals still need live confirmation.
- The host can reopen setup in the instance. Additional room starts use the existing local duty definitions. TEA P1, P2 and P4 remain practice floors and Eden drills remain mechanics sessions. Each seat can request its own protection independently of the host's party toggle. Shared damage and knockback check raise immunity. The host checks current life, target spawn and encounter generation where applicable.
- The AI appearance selector resolves a local humanoid NPC by full name or ENpcBase ID and retains job gear. Duplicate names use the highest eligible ID. The selector applies on party recreation. No appearance assets ship in the package. Specific NPC variants have not been verified.
- Both plugin builds, both ACT readers and the desktop compiled with zero errors. Blue reported three warnings and Orange reported 23. All 14 distribution files matched the staging hashes, both nested archives matched their nine descriptor entries, and both manifests contained the same pair of room hashes. At the user's request no tests, live checks or installation followed. No release was published.

**Local installation, 2026-12-25 JST.** `Builds/Lan-Unified-1.0.6-1225/Moniqi-Practice-Windows.zip` contains desktop revision `639338001852852385`, Blue `271ca836-7be7-4fdf-b394-f3714f4aff77` and Orange `a22cf28c-90f0-4b47-b8f7-32d2f0f22088`. The ZIP SHA-256 is `34EF575DE24656B0FB2047B31935683558CAA20AE5CCD1A34DFB92A301B8F7DE`. Both plugin packages and the desktop compiled at `1.0.6.0`. The build retained existing nullable-reference and obsolete-API warnings. The installer verified the nine plugin files, both room hashes, registration identity and enabled state in the recorded Blue and Orange profiles and the additional managed Orange profile selected by the desktop's default path. Both desktop directories and three shortcut targets matched. Each installation has a local rollback copy. No storage choice was changed.

This package includes the earlier Dragonsong mechanics, session progress and life protections. The shared player path flushes elapsed time before input, resolves native aliases missing from the initial catalog and reprojects declined requests without replay. [Pet registration](Combat/FAIRY-COMMANDS-BRIDGE-20261027.md) now tolerates delayed native readback and checks the same summon identity for command admission and execution. Compilation and on-disk checks do not establish the loaded version, all 21 job behaviors or live host and guest agreement. No automated tests ran for either installation. Both clients need to reload the matching package. Nothing was published.

[DEPRECATED] The first integrated installation used desktop revision `639337988405575289`, Blue `49c3b2d5-27e0-4ce8-b2ab-00b79ed53941` and Orange `95a63cfc-8937-41c4-b197-5ebad2ae1eb4`. It preceded the shared input and pet registration changes above. The earlier LAN preparation candidate also predates both installations.

**LAN preparation candidate.** `Builds/Lan-Live2-1.0.6-1225/Moniqi-Practice-Windows.zip` contains desktop revision `639337923970763379`, Blue `823790ad-859a-4cdc-9e67-84ef6c7f88a6` and Orange `5fe50b7d-3d97-41df-826c-ea59502ce0ca`. All three compiled at `1.0.6.0`. The ZIP SHA-256 is `0D1CE210A95F514C19686E2AA485B73DED856A118D748888F1F5AA08468AD553`. This is an unpublished local development build. See [room ownership](ROOM-LOCAL-OWNERSHIP.md) for preparation actions, exact shield lifetimes, entrance positions and native target signs.

**Evidence boundaries.** The previous Orange build `d04e70d4-ecd4-4b0f-9781-ea50080196a3` was exercised in two local clients. The observer saw the guest emote and fairy. The room agreed on all eight party maximum HP values in 122 paired running samples. Initial human-seat offsets reached 20.50 yalms. The guest saw a pre-pull shield missing on the host. A long opening frame coincided with a temporary clock discrepancy. This candidate changes the opening and reporting paths. First-use compilation remains a possible contributor to the frame cost.

An intermediate Orange source build passed 26 focused cases, including rapid target-sign clearing and three-client Recitation and Adloquium. A later extension passed 27 of 29 cases. Both failures read the host player's dynamic proxy outside its test client context. The fixture now reads the correct native copy. The user asked to stop automated testing and perform live validation personally. No later run certifies the amended fixture, Deployment Tactics timing, the final package or physical LAN behavior.

[DEPRECATED] The manual IPv4 and first live candidates below predate this preparation update.

**Manual IPv4 candidate.** `Builds/Lan-Key-1.0.6-1225/Moniqi-Practice-Windows.zip` contains desktop revision `639337809899397831`, Blue `a51670da-37d7-4b19-823a-c8de510df666` and Orange `7f0f0409-340f-4005-8e62-39d6bb7f292d`. All three report `1.0.6.0` for CN `2026.11.25.0000.0000`, API 15. This is a local development package. No user installation, game restart, push, tag or publication was performed.

[REMOVED] Adapter selection, address suggestions and port entry in the practice panels and Game Hall. The host enters a single virtual or physical LAN IPv4 address. The operating system assigns the port. Guests paste only the private room or table key. The optional guide covers UU, Radmin and same-machine play. Two clients sharing one saved profile now keep separate LAN identities. See [room ownership](ROOM-LOCAL-OWNERSHIP.md).

**Focused checks.** Blue and Orange each passed the same 97 source cases. The bridge passed 162 tests and the control client passed 101. The packaged desktop passed 45 offline room UI checks, including key casing, input isolation, guide expansion, old plugin feedback and widths of 840 and 1160. A pair of independent processes used the packaged plugins for TLS hello and heartbeat exchange in all four Blue and Orange host and guest combinations. Two separate mixed-channel loopback runs covered eight practice message types per direction. The three-seat card harness checked hand privacy, reconnection, scoring and the next deal. Only the Orange Game Hall exposes the card table to players.

**Archive verification.** The Blue and Orange plugins extracted from the Windows ZIP each passed the same 96 focused cases. The runtime adapter created a loopback room from one typed IPv4 address, exposed a key to the host, admitted a guest using only that key and dissolved the room. The scenarios covered eight seats with three simultaneous reconnects, one copy per boss through countdown and return, ground field recovery, guest action settlement, healing and revival. The selections overlap the source checks. See `PracticeConsoleQA/lan-verification.json` and `PracticeConsoleQA/source-checks` in the candidate directory for counts and case names. These checks do not constitute a full release regression.

The packaged desktop passed 215 update checks, 98 distribution checks, 49 bundled update checks and 104 login preparation checks. The published `1.0.5.1` reader upgraded an isolated copy, matched all 14 files, preserved an unrelated file and did not offer another update. Two Blue and five Orange framework samples each resolved 5,723 types. Both isolated profiles passed the native repository and plugin manifest checks. The Orange settings and hooks readers accepted the test profile. The test clients used loopback and simulated game state. Physical LAN, UU or Radmin routing across computers, native visuals, voice playback and live duty outcomes remain unverified.

| Artifact | SHA-256 |
| --- | --- |
| Windows ZIP | `90D5EBF42B0B27CFE11E9D49C6B9B5AAE43531D2AE4861AE37921724B877565B` |
| Desktop EXE | `7F0C3E8829498B6EF8A0E2937C07D099DD101191AD7D6CAA4697F8F14DB24C9C` |
| Blue DLL | `AC52E6BDA04A027F21ACD7CF2D20AE12F4465878B73F775EBAB9945E038EA613` |
| Orange DLL | `4C1714354A35BEA83CB59944EFC5B00B408325B2168B532B99047C06F03DD0F4` |

#### [DEPRECATED] Adapter selection candidate (2026-12-25 JST)

**Earlier local candidate.** `Builds/Lan-Dev-1.0.6-1225/` contains the Windows desktop and both `1.0.6.0` plugins for CN `2026.11.25.0000.0000`, API 15. Desktop revision `639337705901289079` pairs Blue `6fee1b98-f508-40f0-8ed1-6a95e336f583` with Orange `a2d341d3-e004-4ea7-a163-8893634f4d1b`. No installation, push, tag or publication was performed. The 1.0.5.1 release below remains the public baseline.

The package combines [direct rooms and the card table](ROOM-LOCAL-OWNERSHIP.md), scene and seat recovery, movement interpolation, player appearances, in-instance setup, [healing and resurrection](Combat/NPC-HEALING-POLICY.md), AI options and the countdown, Machinist, Dragonsong and Sage changes from the same working tree. The Game Hall's current multiplayer activity is Dou Dizhu. Action Lab stays local until its combat and relic state gets a room projection. Spending the last Addersgall charge preserves progress on the 20-second recovery clock. The D4 caster places a ground limit break during Dragonsong P5 meteors. Wildfire and pet departure presentation and some limit break timings remain approximations.

**Focused evidence.** The first source selection passed 1,038 Blue and 1,039 Orange cases. Orange included one additional saved-alias case. After the final movement and target-generation changes, Blue passed 42 and 614 cases serially and Orange passed all 656 together. The latest case names match across both channels. The two selections overlap. The bridge passed 160 tests and the control client passed 97. Engine checks passed 27 Machinist and four summon cases, Addersgall recovery and four clock profiles. Layout checks covered local, host, guest and older plugin states at widths 840, 900 and 1160, plus two expanded views. These are focused development checks. Neither full release regression was run for this build.

**Packaged binaries.** Both plugins recognized the paired manifest and hosted TCP/TLS loopback sessions in turn. Each direction covered eight practice message types. Three table seats completed a deal, a disconnect and reconnect with the same hand, bidding, play, passes, settlement and a second deal with consistent scores. Two Blue framework samples and five Orange samples each resolved 5,724 types. Both profile readers and the Orange launcher settings and hooks checks passed. The extracted Blue and Orange plugin archives each passed the same 75-case package smoke, with all nine plugin files checked against the package manifest. The desktop passed 207 update, 94 distribution, 49 bundled upgrade and 104 login preparation checks. The published 1.0.5.1 desktop read the local offer, replaced all 14 files in an isolated copy, preserved an unrelated file and declined a second update. No launcher, account login or live game was exercised. Multi-machine LAN, UU and Radmin behavior, native rendering, voice suppression and actual kill timing still need field observation.

`PracticeConsoleQA/lan-verification.json` records test counts, hashes, loader samples and scope. `PracticeConsoleQA/source-checks/` contains the selected case names and outcomes.

| Artifact | SHA-256 |
| --- | --- |
| Windows ZIP | `574308D5F7C297B6617A4D759F1C38D078719B948183CFCA3D7FD19E827BB0E5` |
| Desktop EXE | `FC2E15896D17E5B5DD231F68BE37806DE912A43D8351DD062BA3ED654FD9F348` |
| Blue DLL | `C836E5F5286B854BB64B3FC4408A2A46DA16CD25980B63B73CB348EA2BBCB770` |
| Orange DLL | `D560B1BE4FAB6EE90A0329597C01163FBE0A1E5AE4C6A10D8E02D22C4768496B` |

### Tataru Helper 1.0.5.1 (2026-12-24 JST)

**Patch.** `v1.0.5.1` targets CN `2026.11.25.0000.0000`, API 15. Desktop revision `639337168558295143` upgrades `1.0.5.0` through the message center. Blue `8a7cfa86-d6b5-4493-8d12-4f49f6aa10a3` uses the `15.0.4.2` baseline. Orange `79b97e15-969d-4c71-baf7-26e868e8111e` uses `26-12-23-01`. [DEPRECATED] The separate compatibility and combat development packages were superseded by this combined release build.

**Freeze.** Input tree `70001caaaa5a39d482a744bbee2d6a04bb9fbc83` was frozen at `2026-12-24T13:50:03Z`. The source manifest covers 3,646 files, SHA-256 `F0B70A2DB01A9914AE0DE1781620204F2AD50ACC43A0E65E1217FB7AFCAA520B`. The 822-entry binary and verification inventory has SHA-256 `745288BB6E3242122B0151CE40C9D688B2FE15F70505AC8B9FA049F6EA8FC8D8`. Only the README, current state and this ledger changed after the freeze. Runtime tests used the two plugin archives extracted into separate test directories.

**Verification scope.** This release has an explicit one-time exception to the two full encounter core runs. The Blue full run was stopped and Orange full was omitted. Neither counts as a pass. The unfiltered bridge, both focused selections and an explicit linked P5–P6 run completed serially. Counts can overlap. The linked Reaper party check exercises both Wave Cannon stacks after carrying cooldowns from P5. The focused selections cover compatibility, TOP timing, emergency LB, P5 movement, P6 mitigation, TEA P3 and healer decisions.

| Suite | Executed | Passed | Failed | Skipped | Filter SHA-256 or scope | TRX SHA-256 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| bridge | 152 | 152 | 0 | 0 | `unfiltered` | `CDAF7E9DC7A7F5396255C80EE46A1DF589D7FFCFB16DBBCE29681A8A7F17409C` |
| focused-blue | 230 | 230 | 0 | 0 | `A5168DBC7F28E40100D0B4EAC6F9AF0BDC4913DC0D39276C70448D065027A8AF` | `71AEEC74360B590ACA66525D42B11A43996F6CCDAEEDC1971FAB3651063D3790` |
| focused-soil | 230 | 230 | 0 | 0 | `A5168DBC7F28E40100D0B4EAC6F9AF0BDC4913DC0D39276C70448D065027A8AF` | `2B40179EEF6099727B0A48D6BC70E430EC7559EFC35458E26DDEEE2E34341344` |
| routes-soil | 1 | 1 | 0 | 0 | `8758739A6EC6C72941A0332B162BC7937BCC108732CEB216A70FFA0E2CC5F767` | `D303D82254A219BE49BD289102F0B1C36FF46DA3A1A32C3BE20F7AD40E94F015` |
| rescue-blue | 16 | 16 | 0 | 0 | `DD79A07BF67F46DE1518D68E41292A5B50B7D7B88F2FF607EBB8FB2D8494997B` | `A61162482194F50CBBDDCFB138F7D9782B43857C5901F272FB13EE654C2CE968` |
| rescue-soil | 16 | 16 | 0 | 0 | `DD79A07BF67F46DE1518D68E41292A5B50B7D7B88F2FF607EBB8FB2D8494997B` | `3E287CB7BFDBC199771FD5E0EBABB95E4F7CC9CD0803261D9007F293A3C04840` |

Both focused runs used `FullyQualifiedName~ReaperPartyCoversBothWaveCannonStacks|FullyQualifiedName~TopOffenseTests|FullyQualifiedName~TopLimitlessTests|FullyQualifiedName~TopTwinsTests|FullyQualifiedName~TopP4Tests|FullyQualifiedName~TopLimitBreakTests|FullyQualifiedName~BlindFaithKeepsTheActualGauge|FullyQualifiedName~TopP2MoogleTests|FullyQualifiedName~TopTargetingTests|FullyQualifiedName~NpcLimitBreak|FullyQualifiedName~LimitBreakGaugeTests|FullyQualifiedName~OpenTwinsAcceptBothVictimsOfOneAreaReleaseUntilFiltersApply|FullyQualifiedName~PendingPlayerHitCannotFollowAReplacedBossAndTheNewTargetUsesTheSameClock|FullyQualifiedName~TopDeltaTimingTests|FullyQualifiedName~TopOmegaTimingTests|FullyQualifiedName~SecondSolarRayRecognizesOnlyTheHitTanksOwnHolmgang|FullyQualifiedName~TopSigmaLaserTests|FullyQualifiedName~TeaInceptionTests|FullyQualifiedName~CriticallyWoundedTeammateReceivesDirectHealingDuringLoopDowntime|FullyQualifiedName~CnBuildBindingTests|FullyQualifiedName~TeaCombatTests|FullyQualifiedName~HealerDecision|FullyQualifiedName~DragonsongRescueHealerTests`. One filter term, `DragonsongRescueHealerTests`, matched no test class. Both channels ran the six relevant rescue methods separately using `FullyQualifiedName~ActualNpcSupportSelectsAndHealsTheRescueAllyOnlyWhenHealingIsAllowed|FullyQualifiedName~CriticalRescueAllyGetsEmergencyHealingBeforeLowerHealthPartyMembers|FullyQualifiedName~ObservedRescueRaidwidePrioritizesPartyRecoveryUnlessTheOriginalAllyIsCritical|FullyQualifiedName~RescueMedicaUsesTheWoundedRangedPairBeforeTheMeleeHit|FullyQualifiedName~RescueAllyBelowTheUpcomingPureHitGetsBenedictionBeforeCurrentHpBecomesCritical|FullyQualifiedName~BenedictionUsesActualRescueActorAndNativeAllyPermission`. The additional Orange run used `FullyQualifiedName=AnoMech.Tests.TopPlayerCombatTests.ReaperPartyCarriesP5CooldownsThroughBothWaveCannonStacks`.

**Compatibility and upgrade.** Two Blue repacks and five Orange releases (`26-12-18-02`, `26-12-21-01`, `26-12-23-01`, `26-12-23-02`, `26-12-24-01`) resolved 5,683 types each under the publisher loaders. Both patch receipt paths, repository and manifest readers, and Orange launcher settings and hooks checks passed. Desktop checks covered 193 automatic update, 104 login preparation, 83 distribution and 49 bundled update cases. The published 1.0.5.0 reader accepted the new local offer and replaced all 14 files in an isolated directory. It preserved an unrelated file and made no repeat offer. Both channel profiles retained plugin identity, enablement, sample settings and unrelated files through a simulated timeout, offline retry and recovery. Only Blue pins a specific runner. The Orange launcher chooses its host. No account login, in-game rendering, DirectX `11000002` reproduction or live user installation was verified.

| Artifact | SHA-256 |
| --- | --- |
| Windows ZIP | `DC1E6E44938844829999923C2594883A3E59D902651C0F15A3C446EAAA9CDF2A` |
| Desktop EXE | `DB4AE66BA78623626C597F0CFFC27A974CA1293FFCD07F2F6F6423189DB8B121` |
| Blue ZIP | `2A4A764154EAC270E5CF3D78B95EE058E2256DE2A408C311353490F0C4EE6105` |
| Blue DLL | `0B50E2693B952B3B6392C174E25F9E8810EE5FDDA7AB0075E26997DD08ED4BEB` |
| Orange ZIP | `6DE65A3E46C3BDD312315A198210CE84848B8C061710EAE13A93362532C67975` |
| Orange DLL | `BB3C6BE43EDFFF6C170981BF6743EFB922B2DBE7CFDAE358E7594CBC3373AAEE` |
| Desktop offer | `E783C086CC0A26F29B4455BAD1982E0912CF558CCA0C06B2944F209795CD9532` |
| Blue index | `A062E4FCD008E1BBA858CF7A6283080EC91ACF9DA2CA4C81E7609972A50AB0CA` |
| Orange index | `041F87A6904C7EF90AEE606085C7942A4B5645CE270F69F9ED013D1CCF6EB652` |

### Tataru Helper 1.0.5.0 (2026-12-24 JST)

**Release.** The Windows console displays `v1.0.5`. Tag `v1.0.5.0` targets CN `2026.11.25.0000.0000`, API 15, desktop revision `639337059662001038`. Blue build `af8ec8e2-6e70-4ea0-92ad-9b4b20ea2d56` targets `15.0.4.2`. Orange build `181872b3-7c89-456a-bc5b-cf935abd7b57` targets `26-12-23-01`. [DEPRECATED] The earlier 1.0.5 development packages below are superseded.

**Freeze.** At `2026-12-24T10:48:59Z` the input tree was `e5aa6457e1563aed6223e07581ac394c258c341c`. The 2349 source records have SHA-256 `F42CDED65D96A38B8015B187C8076F9F804FCFBE24BE9FD923EA227A36A3D5BC` and the 822 inventory entries have SHA-256 `38F72D8D48359EF4B68EEFB8F72CB1BB43B9D85D8F4C39FD4C3BED9A0621E0AD`. The release tree adds only this ledger entry to that snapshot. Both runtime checks used DLLs extracted from the packaged plugin archives. The job engine rebuilt from the pinned upstream revision and the project transforms matched both archived bundles byte for byte.

**Serial verification.** The bridge ran unfiltered. The full [encounter core](../Tools/encounter-validation/test-encounter-core.ps1) was incomplete at publication. The Blue run was interrupted and Orange did not run. This release proceeded before the full regression under an explicit exception. No core pass is claimed. Both channels used the focused filter `FullyQualifiedName~OpeningMightTimesCureBetweenHitsOnlyForAnOutstandingDeficit|FullyQualifiedName~SelectedTowerMoveStartsLocalSteeringAtTheCastAfterTrinity|FullyQualifiedName~AiCastMovementTests|FullyQualifiedName~PartyCureTests|FullyQualifiedName~HealerDecisionFinishesGlareWhenTheReferenceSpearWouldAlreadyBeDown|FullyQualifiedName~HelloWorldAllowsAStationaryDive|FullyQualifiedName~DelegatedPlayerReceivesTheOpeningMonitorOrder|FullyQualifiedName~EncounterDragoonPreparesTheShortBuff|FullyQualifiedName~TopHelloWorldTests|FullyQualifiedName~TopMonitorTests|FullyQualifiedName~HealerDecision|FullyQualifiedName~DragonsongRescueHealerTests|FullyQualifiedName~TopIntermissionTests|FullyQualifiedName~DefaultPartyReopensTwiceAndKeepsLimitBreakForBlueScreen`. Counts can overlap. The mixed selection did not execute the explicit `DefaultPartyReopensTwiceAndKeepsLimitBreakForBlueScreen` case. No earlier run is counted here.

| Check | Executed | Passed | Failed | Skipped | Filter SHA-256 or scope | TRX SHA-256 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| ControlBridgeTests | 152 | 152 | 0 | 0 | `unfiltered` | `70AA800872DF49109A1D33C0E63EEEE43AD9666F9366164ED406FDA2A7A5C2D9` |
| Blue mechanics and healing | 107 | 107 | 0 | 0 | `1FEB6494A448ECF64BEB4BD6966E0BB26CC581BADD7BEF3780881E908F80A9B6` | `9BD3ACEE6B5C1298D713396B1B3A8F9F8B51DD7446FA376DABB394C7C3449047` |
| Orange mechanics and healing | 107 | 107 | 0 | 0 | `1FEB6494A448ECF64BEB4BD6966E0BB26CC581BADD7BEF3780881E908F80A9B6` | `1FFCCB2862A8B4BC36CA80CFF838C689605F9131FEF118B0AA6F12311022A67B` |

**Combat scope.** [TOP](Top/INTEGRATION.md) reserves resources during the twins for the P3 opener and monitors, leaving LB for P4. Hello World samples actual positions, including early contact with an unintended player and further contact after a reported error. The 1.5-yalm distance is an estimate. Both focused runs checked line movement, spread across successive samples, healing reach, pending casts, useful group healing and Haurchefant surviving all rescue shockwaves at 20 and 30 simulation steps per second. These checks do not certify a full clear, live DPS, native movement or every party composition.

**Console and Game Hall.** An isolated WPF session exercised first launch, persistence across five themes, two window sizes and the Game Hall. [REMOVED] The right-side pink wreath and the Game Hall action practice entry. The small left wreath and the original tree remain. Foreground snowfall ignores pointer input and crosses controls. Three sizes covered 3,351 animation frames. Separate motion checks covered minimization, hidden windows, motion preferences and cleanup. The in-game menu uses the shared feature switch. Live rendering and interaction in the game remain unverified.

**Install and upgrade.** The Windows archive has 14 files and each plugin archive has nine. The desktop passed 204 update, 100 login preparation, 69 distribution and 49 bundled update checks. The released 1.0.4.0 updater used an isolated local offer and a verified cached archive. Blue updated directly. Orange resumed after restart across the default cache volume change. Both retained identity, disabled state, settings and Dragonsong progress and found no further upgrade on recheck. Local installation verified a backup, the desktop, three shortcuts and both plugin identities. The selected Blue `15.0.4.2` and Orange `26-12-24-01` hosts each resolved 5,672 plugin types. Existing client sessions remained open. This evidence does not establish a new account login or a live plugin reload.

| Artifact or receipt | SHA-256 |
| --- | --- |
| Windows ZIP | `6B4E60BC01D9040D4369C24452FAA30895511AD0F99AF38318FEAD1530562BCA` |
| Console EXE | `3E0CBB226A326FE8F2A00B1B6C6A3C9FA42A1108691E28A1C3AEC89F7CF1F63C` |
| Blue plugin ZIP | `BA171B43CA2A2872366C7EE83792F0A02623753864CF8D212B42AC98D34FB0A1` |
| Orange plugin ZIP | `45159FC046964243792855468AC527CFC4E03BBC85F65BF8E3B11D7B160B2BF9` |
| Blue plugin DLL | `1C657105EDF0A91511AB609788DC76F3AADB21B01EFC6090521020D69DDE8C12` |
| Orange plugin DLL | `AA36976570D9746966D37BE18EC15FAD070CC925D9EEC00910FB5858162CE811` |
| Blue test DLL | `DC090E460785E8E9AD9DE712DF84A6CA5F0B57DE404C4574C546D48452696348` |
| Orange test DLL | `15AF9A75E454CF77D0B3CE4651F99459DB0897B5437CE58A5BD486955A0573C7` |
| ControlBridgeTests DLL | `A0204B8508F2266BB44977AD3A042D84E31431325498958173D1BDA9EC6BD0FE` |
| Encounter core selector | `A7154768E6C2B7A127C6304FC4AC1B6F2CAF17F5A1945DA3850E55ED129D9542` |
| Update check script | `FBDE475457DF65C3B14297B8B3C4ABDBC32275E204B67EA2FCDA7BA364AF46F5` |
| Login check script | `5273CED723244FA387A5AC655BD3420E159CD88B41CCB4321314F0538885C11F` |
| Desktop offer | `C2A4B926EE271439DC147419C423EE2A5C0280FC96B1C826D06F175A2EC24151` |
| Blue repository | `E98B0B7D5A8C13963ED2FB467482790AB4B44E33B15E02C4F7355D50E9F50A2D` |
| Orange repository | `B46930F26BB542C2936F45CD6088D38E237EF39E35DEE341D8216F1F5942B1FA` |
| update-verified/results.json | `04E172240C1416A4E3B7693894BF1E71AC7EBD748C0CE60F8D2934C31A58589A` |
| login-current/results.json | `BA2161230561DEAE772570FBB66E39FD38DEEE4A76FE06D080DC3DB7634D4EB9` |
| upgrade-ok.json | `A1A1A87C701A68236800B0D055A49B9B8B4FA1266188691236010CCE71D83C7A` |
| preview.log | `55143CE9B457A45F1EA882F49824CFE142277E058165D6A337AD02A43710691C` |
| motion.log | `0CA4884E5EA4416FFCCA55D3A3DC0922F3C2C364BEFB4EEB470CCA1C627D1F8C` |
| snow.log | `1503F231EB0D2D6F3ACB441480D28514455849190F51164598936271F3E69DF2` |
| engine-clean-check.json | `D97AB9ED22E4DAACFB7D0794C10FFE8CCE492DAC797E378C8DCEBF8993F89A3B` |

### Blue and Orange host compatibility (2026-12-24 JST)

`Builds/Tataru-Dev-1.0.5-HostCompat-1224/Moniqi-Practice-Windows.zip` is the local `1.0.5.0` candidate, desktop revision `639336834043320723`. It supersedes TopField-1224 for local testing. The existing desktop and plugin each need the compatibility update once. Subsequent compatible publisher patches and rollbacks reuse the channel's plugin. A changed, unrecognized native library still requires an exact review on the official feed. The packaging SDKs and the CN game image remain pinned.

| Item | Identity |
| --- | --- |
| Windows SHA-256 | `C47FF7B00C231DFC76AEA4AA5CF8BC151A5368E741E1C153E22125F913DBDE2F` |
| Blue MVID | `25490579-af54-4073-923a-f7531db085f8` |
| Orange MVID | `924c40c5-4738-40a0-a324-2fa5808019ab` |

The 1,488 packaging inputs remained unchanged. The archive, channel ZIPs and both indexes agree on a `15.0.3.5` candidate floor for API 15. `Builds/HostCompat-1224` contains 10 passing binding tests, 69 distribution checks and 100 isolated login checks. The Orange fixture switched from `26-12-23-01` to `26-12-18-02` and back without changing the installed plugin timestamp. Offline recovery found the verified previous release. Blue accepted simulated `15.0.4.1` and `15.0.5.0` metadata for file verification and refused other API levels, a host below the floor and another game build.

Two Blue builds (`8314`, `8316`) and four Orange host sets (`26-12-18-02`, `26-12-21-01`, `26-12-23-01`, `26-12-23-02`) resolved the same 5,657 plugin types per channel using the host loaders. The December 21 observation used local runtime assemblies only. The December 23 second distribution used an existing verified receipt. The explicit desktop-to-plugin receipt path also passed for both moved fixture profiles. An earlier inspection of the TopField plugin found identical declared sizes, packing, fields, offsets and constants in 5,323 records across 275 directly referenced native types between the two Orange native revisions. This comparison covers only the observed metadata. It cannot establish native behavior or compatibility with every API 15 release. No account login, live game, installation or publication was performed.

### Lv.80 action and ACT reader package (2026-12-24 JST)

`Builds/Tataru-Dev-1.0.5-Party80-1224/Moniqi-Practice-Windows.zip` is the current local `1.0.5.0` candidate. It keeps Blue and Orange channel compatibility and adds shared Lv.80 action resolution for manual input and AI. Higher-tier buttons now resolve through the owned i475 action graph before checking live combo, resource and conditional replacements. The typical Dragoon case uses Chaos Thrust 88 with status 118 and periodic damage. The desktop detects an older ACT reader reply that lacks `partyNoticeSupported` and asks for an update before reporting the connection as ready.

| Item | Identity |
| --- | --- |
| Windows ZIP | `915DF3BC8DC9110C78FA737CC63081098940A8395EA37ADE1A67AAEA812EFB90` |
| Desktop revision | `639336857421750512` |
| Blue ZIP | `473cc928-5003-46d8-adbd-943dbb06b71c` |
| Orange ZIP | `bb97442a-ce8b-4b58-80cc-b3c6f77b92cf` |

The archive passed 14 desktop, two nine-file plugin, both embedded ACT reader, and 12 placement checks. The ACT reader isolation passed for old and new capability replies and the temporary overlay lifecycle. Focused combat checks passed 73/73, the final 15 high-tier and native-damage checks passed 15/15, and the 21-job graph found 57 distinct higher-tier buttons with live Eukrasia and standalone isolation. The final focused run was not a full duty clear and did not replace the user's running ACT or game files.

### TOP and ACT development package (2026-12-24 JST)

`Builds/Tataru-Dev-1.0.5-TopAct-1224/Moniqi-Practice-Windows.zip` supersedes the Merged-1224 candidate for local testing. Run `PracticeConsole/MoniqiConsole.exe` beside the two packaged plugin archives. The desktop compares revisions even when the displayed version remains 1.0.5. A previously requested ACT connection can finish once that ACT process exits. Wait for the reader-ready status before reopening ACT.

| Component | Build or host API | SHA-256 |
| --- | --- | --- |
| Windows ZIP | `1.0.5.0` | `E0FA9C4488083E040B8F9650A921B9CD059C4CE8AF7A24F0A2DEC07148F58CFB` |
| Desktop EXE | `639336509061950835` | `C765054D0E2C9DB388C9BCFD7D4E6CE70FF01077EE75787DDA88326BFEE602EB` |
| Blue ZIP | `9fd47d31-a423-4e4a-9fb0-fad4db0dd03d` | `45E1E45B140FFD64446C6051BAC29BD130B278E0189D85BCE1D59F5E67682EC7` |
| Orange ZIP | `ac295dd3-8616-4bc6-9690-2f1018eb95a4` | `A51AEF62633B8E8D73EA5161C76CD1E15B074795FD801F6AECB71E105653F3EC` |
| DieMoe reader | `3.8.4.287` | `3C0D1AE20018FD93031986B189736F1C3B8EDD10B15532E5B6BFB30F4E0F4E8A` |
| Cafe reader | `3.6.2.279` | `77DDCEC96E3DDCA1412CD7F90A4C98855962905DB267794C4960FF54794BC175` |

**Scope and evidence.** The two `SinglePath.targets` builds include the inn panel, P2 opening and Firewall handling, immune area recipients, twin movement, P2.5 transition, Hello World and limit break scheduling. The ACT readers temporarily unlock the matched DPS window during practice. `verification.json` records all 14 Windows entries, nine entries per channel, distinct assembly IDs, room fingerprints and the embedded reader hashes. Both readers differ from the preceding package and match the staged host-specific outputs. `build.log` records zero compile errors, three Blue warnings and 22 Orange warnings.

**Verification limits.** `Builds/Top-Fixes-20261224/validation/focused-once.trx` records 11 passes and one failure on an earlier source build. Samurai hit both actors but did not use action 25781 in the observed window. The follow-up Samurai and transition edits were compiled only. No repeat encounter run, live login, visual or audio check, ACT interaction, installation over a running copy or remote publication was performed for this package.

### Merged development package (2026-12-24 JST)

`Builds/Tataru-Dev-1.0.5-Merged-1224/Moniqi-Practice-Windows.zip` combines the local TOP P5 to P6 transition, MLM strategy, Dragonsong P2 threat and interception, P4 orb growth, P5 Wrath, early pulls, Scholar Embrace, host-controlled AI bonuses and both ACT readers. Both plugins were compiled from the shared working tree with `SinglePath.targets`. None of the 1,352 monitored input files changed during the build and checks. All 14 Windows archive entries matched the staged files. Each plugin archive contained nine verified entries.

| Component | Build | SHA-256 |
| --- | --- | --- |
| Windows ZIP | `1.0.5.0` | `223E0FFDA17B9FA415ACBA05A6EF534CC9B550617F0B93A8C2D766ED3B192E66` |
| Desktop EXE | `639336434757170059` | `CAAF4A206D86734C1DB3DEFB1DADD37CC4B68E8BAA5B648521B7BA97D30B6D8B` |
| Blue ZIP | `5e89885c-69c1-466d-b5e5-52e4145dae03` | `78CBF1CAABA2007AEF76E1B4A8F22AA9BF6F3152F8E88700A162E64944B51622` |
| Orange ZIP | `2ac21c4a-f615-46de-a4d9-b4d208ffd3d0` | `708512A47675838DFC6DFC4F25651352A94938880E7F4EEBC98F9C2C9EA89BFB` |

**Runtime and desktop.** Both test directories used the corresponding archived DLLs. Blue passed 206/206 in `checks/blue/focus.trx`. Orange passed 198/198 in `checks/soil/focus.trx` and 8/8 in `checks/soil/bonus.trx`. The latter eight cases exercise six methods in the partial `TopPlayerCombatTests` class. The two channels have identical case lists with zero failures or skips, including 12 transition cases. See `checks/verified-cases.txt` and `verification.json`. Both loaders resolved 5,492 types. The desktop passed 11 party bonus UI checks, 28 ACT setup checks and 40 JavaScript checks. Both embedded ACT readers, the meter, timeline and practice XML matched the prior ACT package byte for byte.

**Upgrade checks.** The bundle passed 92 login preparation, 188 automatic version and 61 distribution checks. `Tools/verify-bundled-update.ps1` now checks the original DLL in place during same-version upgrades and recognizes the three-part displayed version when the revision component is zero. The 49 checks passed separately from 1.0.4.1, 1.0.5 UpdateFix and 1.0.5 ActDpsTts. An isolated 3.1.2 Orange launcher with framework `26-12-23-02` also selected the new plugin during direct login preparation from UpdateFix, reused it on retry and passed the native settings and loader checks. See `checks/upgrade-*.log`, `checks/soil-patch-direct.log` and `checks/patch-soil*.log`. No user installation, client session or ACT configuration was changed. The camera, audio, combat and actual account login still need in-game observation.

### Tataru Helper 1.0.5.0 (2026-12-23 JST)

**[DEPRECATED] Local development package.** `Builds/Tataru-Dev-1.0.5-UpdateFix/Moniqi-Practice-Windows.zip` contains desktop revision `639336284871598848` for CN `2026.11.25.0000.0000`. [DEPRECATED] Desktop revision `639336245732293974` could lose the available plugin action on a network timeout. Both plugin archives are byte-identical to that candidate. All 14 ZIP entries matched the packaged directory.

| Component | Build | SHA-256 |
| --- | --- | --- |
| Windows ZIP | `1.0.5.0` | `A1E1C245E37621E9F82BD9A2F08CC3A98CB6EB1F12C291ADDC88D88A5D281C60` |
| Desktop EXE | `639336284871598848` | `40F3C03D19173840AF4CB7CE8251CDAEB380DA67DA5B71363D5570D94621D51D` |
| Blue ZIP | `d94315f2-30b5-4026-8a26-379d65b2184c` | `E9C895E1D223810C577C0AF37BF9AFB095E30EB6C8967E2E7B8E676D17B92D51` |
| Orange ZIP | `c8a3212d-626e-4745-87ac-f16469faa92b` | `9E0D81C674AAC21666DF0351A7EB7335EB63CF1A7FB0FF2BF7B3FA76D0FB8545` |

**Checks.** The packaged desktop passed 188 update checks, 61 distribution checks, 92 login preparation checks and 49 bundled update and WPF checks. Suites overlap. The timeout fixtures started from the actual 1.0.4.1 archives, kept inspection read-only, exercised the confirmed upgrade, verified repeat behavior and rendered the message center before and after the upgrade. The Blue and Orange loaders each discovered `AnoMech.Plugin` and resolved 5,478 types. The baseline login suite replays the verified Orange release metadata. In a separate disposable profile, the 3.1.2 launcher and `26-12-23-02` framework passed offline upgrade, subsequent login preparation, current publisher metadata comparison, official configuration checks and plugin loading. See `updates.log`, `distribution.log`, `logins.log`, `offline.log`, `loader-*.log` and `publisher*.log` in the candidate directory.

**Field boundary.** A read-only check found the earlier 1.0.5 desktop, a matching 1.0.5 Orange plugin file and receipt, and a game snapshot from Orange `1.0.4.1` build `70eda868-f591-43da-97bb-fd38fb2080be`. With the helper feed unavailable, the revised desktop identified only the Orange framework `26-12-23-02` as pending and left the installation receipt unchanged (`inspection.log`). The original screenshot alone does not identify which online service timed out. No game session was closed, no user installation was replaced and no release was published. Account login and live game behavior after restart remain unverified.

### Tataru Helper 1.0.4.0 (2026-12-22 JST)

**Release.** The console displays `v1.0.4`. The tag is `v1.0.4.0`, CN `2026.11.25.0000.0000`, API 15, revision `639334766378205197`. Blue build `b3a8ed43-da30-482f-8fe6-a36fadeffd29` targets `15.0.4.2`. Orange build `ad1577cb-10aa-471a-be03-b42fc10b0082` targets `26-12-21-01` and retains `26-12-18-02` compatibility. Both packaged registries expose Dragonsong, Eden and ten training layouts. The fifteen room choices belong to Dragonsong and Eden.

**Freeze.** The input tree was `35a56ad243059ccb65ca67f91cb33dc8c1bcbf88` with 3247 source records, SHA-256 `B9737F30AAF17BD4C55819A9136E830935B15731C7C24803C224314EB13B0C8E`. The 824-entry inventory has SHA-256 `2D450794449F210826CAF3B3CFC01170AE6305D0EFCED9DB3C8D7799CAD72074`. Each runtime test directory used the DLLs extracted from the corresponding plugin archive. The release commit adds only this ledger to the frozen tree. The earlier candidates were superseded. One reported four failures in the first channel. The final source adds the mist regroup, updates the D2 route and handles a transferred ice tether. It also suppresses the second Provoke marker observed on the relay. A later candidate exposed missing Ninja shadow cues on the host. The final build forwards those cues without replaying damage.

**Serial verification.** The bridge ran without a filter. Both runtime channels ran the same focused filter and the same `Tools/encounter-validation/test-encounter-core.ps1` selection, including its manual case audit. The focused filter was `FullyQualifiedName~DesktopRoomTests|FullyQualifiedName~RoomClockTests|FullyQualifiedName~FruRoomMovementTests|FullyQualifiedName~SeatDispatchRegressionTests|FullyQualifiedName~ScholarPullInputTests|FullyQualifiedName~ProvokePresentationTests|FullyQualifiedName~BunshinReplaysOnceForOwnerHostAndObserverWithoutASecondDamageResult`. Rows can overlap.

| Check | Executed | Passed | Failed | Skipped | Filter SHA-256 or scope | TRX SHA-256 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| ControlBridgeTests | 147 | 147 | 0 | 0 | `unfiltered` | `4F73403D657C49322C434B4250B5C751DA1D0410356404095CD7263B3241DB0F` |
| Blue room and action checks | 52 | 52 | 0 | 0 | `041CC8340B90EA04F747C9FD1D94FDF8BBF47D1C596005DA42438085CC1E5AE4` | `97B44BDEE45F1B1A2A2303E5DECEA0001B6EE7224BDAE8657C381B12E278C052` |
| Orange room and action checks | 52 | 52 | 0 | 0 | `041CC8340B90EA04F747C9FD1D94FDF8BBF47D1C596005DA42438085CC1E5AE4` | `925984108C2DE56B9C32FD91C00195502A3F6C9CF07B8F7185998B41ED3CDBD3` |
| Blue encounter core | 922 | 922 | 0 | 0 | `C5E69183EA3E131EFE183241E3EA51EF3F6041D787B38C0DA1A410378D378CE2` | `25F25198E4BDB1A790E9F61FC82B23261B3F0BD10345397BEEEBA39EDA9F0A36` |
| Orange encounter core | 922 | 922 | 0 | 0 | `C5E69183EA3E131EFE183241E3EA51EF3F6041D787B38C0DA1A410378D378CE2` | `946322DDAB5ACBEE39028095BBB9CF03E8CC898AB5B9ABFE2F49840B077080AD` |

**Installation and compatibility.** The Windows archive contained 14 files, and each plugin archive contained nine. The update and login scripts passed 164 and 96 checks respectively. The released 1.0.3.2 updater applied the new bundle on both channels in an isolated path with spaces and Chinese characters. The first Orange check could not reach the official version service. Retrying with the same profile succeeded. Reopening in a new process retained the plugin identity, disabled state, settings and Dragonsong progress. Framework checks resolved both packaged plugins on the stated bindings. No account login, running client upgrade, native rendering or third-party plugin compatibility is certified.

**Room and input evidence.** Two headless processes used the default public WSS relay with one packaged channel on each end, then exchanged host roles. Both Eden runs matched the phase, pull, 10-second countdown, seven fire events, one D1 return, four separate single-target eruptions and reset. The two Eden streams matched the ordered actor, sequence, action and target lists for 506 and 508 effects through the fourth eruption. The largest sampled countdown difference was 0.233 s. Return detection differed by 0.351 s and 0.447 s. All five Ninja shadow strikes per run matched the owner views, damage receipts and room playback with no duplicate cues. Both Dragonsong P2 openings matched the ordered streams through the second auto. Each showed one MT Provoke, then two MT-only autos. The tests used simulated clients and a public relay. Latency and disconnects remain network dependent. The invulnerable Eden simulations recorded 0 issues and did not test a full clear. Controlled tests covered transport interruptions and terminal authentication, protocol and HTTP failures. The Scholar checks exercised Recitation, Adloquium and Deployment with a staged boss selected, including a cast spanning the pull, and party engagement before personal damage for Aetherflow. Both processes claimed a prepared engine in all four runs. The largest measured tick from nine seconds before the pull to three seconds after was 221.4 ms in Eden P3 and 487 ms in Dragonsong P2. The 1.2-second round-trip regression checks bait selection and escape before the sweep. The timing samples include headless simulation and exclude native rendering.

| Artifact or receipt | SHA-256 |
| --- | --- |
| core-blue regression.json | `AB66D17140221E99711BBE01D89CB54FA9A9625F8A4CFDC473323041D7479316` |
| core-soil regression.json | `DF6EEA9753D569C36C78E947689DDBDB5D801742E1A382304896556B869F3686` |
| Windows ZIP | `03B91EA91D015AEFE97D98FDA5E6127B289B61BDD2923178BDE5F5C664C098C0` |
| Console EXE | `E7CCD2628E1CCE37A91EF7E29194718566FF7EEAB04CB332F024862973E1AD5D` |
| Blue plugin ZIP | `FECBB8795307552201EB53942BE23C2927079168D00B719E6021FF3CC1595A9B` |
| Orange plugin ZIP | `950F57DECBED7CAECAF03393E0DDF45B0BCBCFB5124BBF097198489E9479DAC9` |
| Blue plugin DLL | `07C87727012DA56F6942139B5017027A31E054BB696543648D2419042D037025` |
| Orange plugin DLL | `00CDABE8B83405E8FB41BD0726D2CF429F819CF563F4981A3A130A515E331B27` |
| Blue test DLL | `7FEEAB317FF4376920DA206AA471285C67356B52AE4418F6D66F8C4FB2B2BC65` |
| Orange test DLL | `4C0EF526AE8202E5565BD5668D99CAC9637123E70D2242456EC986DD10E072E3` |
| ControlBridgeTests DLL | `C4F6EEA1BBE6463B6280A6E0A9ACACBF567AB5A12A925E73D9016EE1101FD9C9` |
| Encounter core selector | `A7154768E6C2B7A127C6304FC4AC1B6F2CAF17F5A1945DA3850E55ED129D9542` |
| Update check script | `75FFA65FD17540055F483471792D632F89A747B9129F86FA20FFDDC359255A20` |
| Login check script | `604F4DB78E7C892F279CB126D3DD927109DD4DC8AC7A5C3DBCC2F80E87E8B953` |
| Desktop offer | `801F2055953565BFBE839114A4E4D709814242E114A2EE412BC5E9C2DB25FDEC` |
| Blue repository | `429F5C96B4C0869AE095CB17453CB26023230B2A81F984B2B3E1E63D7C36D36A` |
| Orange repository | `F079151141D9F961F7254FD1A358844AADB537B7451D551E78326B6EF5EED928` |
| update-verified/results.json | `61D5763213AD09CD945D40123AE03C13FCB1A96983332DF51044F53375FAA39E` |
| login-verified/results.json | `C44928172D82CE56E23FA57520FAA766554C26459065E91F1C1A3CA91D8D5843` |
| upgrade-ok.json | `DC71705E4023E91CC2BAD06BFA14F6B4816BACD7FC6971983AA2D3CC5897B9FF` |
| room-results.json | `57CBC6AF3F01BC9A9C6F785474FDCD5EABE7D93C4E96933E2C889253453465F1` |
| room-performance.json | `735081642041592A44437A60A9C8D2D94AA33D874250B5A9A6529BEC90CD62FA` |
| entry-blue.json | `AD339B6037689FB6231D73CACC748660C6AF943F6FD121474B1A68971C9261DF` |
| entry-soil.json | `D409D054563D83C2F75FB85F5BA6A870A4A76E975A88ABE9A99F0D5E770B61D6` |

### Tataru Helper 1.0.3.2 (2026-12-21 JST)

**Release.** CN `2026.11.25.0000.0000`, API 15, revision `639334268335153477`. Use the independent `v1.0.3.2` tag. The embedded predecessor is `1.0.3.1`. Its original updater rejects the production directory with a trailing separator. The external offer requires a full download for this transition. The legacy root descriptor and previous release assets stay intact. See the [player notes](../Tools/PracticeConsole/ReleaseNotes/1.0.3.2.txt), [Orange compatibility](DEVELOPMENT.md#desktop-release-notifications-2026-12-21-jst), [Eden routes](Encounters/Fru/README.md#cn-party-finder-movement-and-teaching-2026-12-21-jst) and [Dragonsong review](DSR-REBUILD.md#mogu-strategy-review-2026-12-21-jst).

**Build identity.** Blue `737b97b4-179d-45bb-b9d6-5b05c83ee5f4` targets Dalamud `15.0.4.2`. Orange `d539940b-67df-4c29-8061-4c0cad48ec2e` targets `15.0.4.3` from `26-12-21-01` and also accepts the validated `26-12-18-02` pair. The isolated source tree `15feb79066e748284b5bd9cb68bfe717c4b3ebaf` preceded the release documentation. The source manifest has 3092 entries. The frozen inventory has 824 entries, including the console, packaged plugins, test assemblies, archives and feed. All encounter runs use the DLLs from those archives. `previous-host.json` identifies the previous Orange installation used for compatibility checks, including six framework DLLs whose contents differ from the current release.

**Regression.** The [encounter core](../Tools/encounter-validation/test-encounter-core.ps1) checked 106 groups per host, including the required manual jobs. The complete Blue core and the unfiltered bridge ran after the final desktop freeze. The Orange core and six supplementary plugin suites are additional evidence from the original runtime inventory `CCC99189F3869C157CE8EEC888DC2AE332201C13FD304C596DFDF9BAEA1DDA43`. Only six desktop and packaging files changed during the path correction. All 795 test files and both plugin archives were compared byte for byte against the final inventory. The original supplementary results and filter hashes were retained unchanged. Additional checks cover the two framework bindings, job actions, four Fall of Faith lines, all five Eden routes, shared tether users and the revised Dragonsong movements. The P1 cast probe follows solo and room simulations with no player damage input through the final raidwide and Steel release. [DEPRECATED] The earlier frame cap ended the check before the late Scholar decisions. The table reports each run separately. The same scenarios run against multiple frameworks.

| Suite | Executed | Passed | Failed | Skipped | Selection SHA-256 | TRX SHA-256 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| ControlBridgeTests | 143 | 143 | 0 | 0 | `unfiltered` | `8C163C55D66A269EC8C9E2251D9BB7CEA65A32638C50C004A7F948BD96801B37` |
| Blue jobs and binding | 55 | 55 | 0 | 0 | `222B95A78F4B534AF70C8FD0B8EA739F003A833688D59964E32BD4BCF4106D14` | `210B882851624D012F3B4F20476DDA0C64FA8B32E462CE3998A52A71C90359F2` |
| Orange jobs and binding | 55 | 55 | 0 | 0 | `222B95A78F4B534AF70C8FD0B8EA739F003A833688D59964E32BD4BCF4106D14` | `F8B171E78787A596926951AFFF502783BD371C67675D364C7FF1C09C0C1DD0BF` |
| Blue Eden and shared tethers | 351 | 351 | 0 | 0 | `06A177D6545621D753C554505EE7DE3EEE4CDED8138CB889EACD3310F0D95727` | `2E1D26B16578BDE0B7E48B1562BDF1683B59DB46E399D1A414B8F62D55F9DE43` |
| Orange Eden and shared tethers | 351 | 351 | 0 | 0 | `06A177D6545621D753C554505EE7DE3EEE4CDED8138CB889EACD3310F0D95727` | `6EFD1224C547DB58D893CA90DCA5FE762EE523056DD7E8EEBF629C095E72BF0C` |
| Blue Dragonsong | 1248 | 1248 | 0 | 0 | `20D6DCF1011FEA24E782E53F6E01BB7E2A71732F1F98F1D128F4324199A8B943` | `E001DE2755FCC2076A29D2E7B94CC8A4DFA01755BD80E3EE3CDDD848783DDB3A` |
| Orange Dragonsong | 1248 | 1248 | 0 | 0 | `20D6DCF1011FEA24E782E53F6E01BB7E2A71732F1F98F1D128F4324199A8B943` | `B80409F94691359865E3AA697E134B0991F61454CA17F491DD496607F001DFC3` |
| Blue encounter core | 899 | 899 | 0 | 0 | `C5E69183EA3E131EFE183241E3EA51EF3F6041D787B38C0DA1A410378D378CE2` | `4460F276FDC31E5E39FE9BD2DF75AE577D855E56651122BE8B37DABDD75D388C` |
| Orange encounter core (runtime inventory) | 899 | 899 | 0 | 0 | `C5E69183EA3E131EFE183241E3EA51EF3F6041D787B38C0DA1A410378D378CE2` | `6A6267DFC3F3B6F0D7FCDAD199F32DAE2952D4B9983979C709D6D2422B8EAD1A` |

| Artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` | `061DD3360180135E1533E8B218DC548D0E58C25807593BEF549FE94E35E03AD7` |
| `frozen-binaries.json` | `81E4F3F9E8A4A76C12A1B9832ED1D3A7ECA73EECB7E8D7010EDDEEE5D7526F28` |
| `previous-host.json` | `A280D363224C34DDBC3A55CB27F4C84A18192C8F865D803A78A36F13BD8A6BF8` |
| `src/Tools/encounter-validation/test-encounter-core.ps1` | `A7154768E6C2B7A127C6304FC4AC1B6F2CAF17F5A1945DA3850E55ED129D9542` |
| `tests/bin/ControlBridgeTests/release/ControlBridgeTests.dll` | `AF750A4E80AD20452F41B7E50B402405BD9733BADCAF2DAE19D83CC0A42278E7` |
| `tests-blue/bin/AnoMech.Tests/release/AnoMech.Tests.dll` | `4CF3D240CCA4743A0F9125F3AC52277E0CB221A2334F699A128B300DF51969FD` |
| `tests-soil/bin/AnoMech.Tests/release/AnoMech.Tests.dll` | `75098240CEE306C78EC51CC9418654399997BD9A431FFA288DABB0ADBDE65129` |
| `tests-blue/bin/AnoMech.Tests/release/tataruhelper.dll` | `5BA13DB05E6F05B20DCFEAB9290B61249B197E285EC00D3F52E9E15142B7E45E` |
| `tests-soil/bin/AnoMech.Tests/release/tataruhelper.dll` | `CDFB825427CEB1F5C1E3501DE7E577573D73B0FC464814AB36B06A7E97422382` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `4F1F6EB1154E3C18ED3401855674DC339584D76F0EF6EED998F5E3C011AA8373` |
| `dist/Moniqi-Practice-Windows.zip` | `453C89E669303BFEA062306238BC60D1F5014B17F5E16EF05F72412F376D84C8` |
| `dist/PracticeConsole/tataruhelper.zip` | `9D2297685120918BE869FA01AC903AB27956001C3C447C5E25B07AB8E6B2F2C6` |
| `dist/PracticeConsole/tataruhelper-soil.zip` | `16C4EAA8521795F4E1F4AA8C59E2AEC9B368DDAE60C91C1E4CB8B71C64550C32` |
| `dist/practice-updates/desktop/2026.11.25.0000.0000.json` | `2C549335FC4AB560979657AA3C789053B44155E152F312F2A1B8FF40D037608D` |
| `dist/practice-updates/dalamud-repo.json` | `5A1216D46344C4E322646EF93FB003F1CACA52E8A01F0F5521F9D9A02CCDCD68` |
| `dist/practice-updates/dalamud-repo-soil.json` | `E90596F2431898ACCAC3304EB56260370724187EBD669AE746E8EA07644F7CCD` |

**Installer checks.** The Windows ZIP has 14 files and each plugin archive has nine. All 123 update and 96 login checks passed, along with 14 download and 85 control-client checks. The original 1.0.3.1 executable reproduced the path error during Orange replacement. [DEPRECATED] The earlier test supplied a directory without the trailing separator from the application domain. The fixed updater copied the full package into directory names with no separator, one or two trailing backslashes, and a trailing slash. The path checks also rejected empty roots and invalid package names. In an isolated process the production factory supplied the trailing separator while the executable was loaded. A synthetic next-version offer exercised replacement with the real 1.0.3.2 payload. All 14 files matched, an unrelated file survived, and a new process removed the locked backup. With both login channels and temporary profiles, two 1.0.3.0 readers and the 1.0.3.1 reader requested the full package and stopped before writing. A fresh 1.0.3.2 extraction repaired both 1.0.3.1 profiles with one click. Reopening reported no pending work. The disabled flag, working plugin ID, settings and Dragonsong progress persisted. Two additional profiles started with the previous framework and an empty cache. Login preflight and one-click update each downloaded the official archive, preserved the old folder and reused the installation on the next preflight. The read-only scan identified the exact missing release before one-click repair.

**Framework checks and limits.** Both Orange framework directories passed the official launcher integrity and settings readers. Separate loader processes verified the plugin identity, target, discovery and 4,942 resolved types on Blue and each Orange release. A separate metadata check resolved 1,348 direct framework member references on each host. These checks do not start a launcher or the game. Account login, third-party plugin interaction, live Fall of Faith rendering and intermittent client shutdowns require client observation. Earlier pulls with the recommended roster are documented separately from this freeze.

### Tataru Helper 1.0.3.1 (2026-12-21 JST)

**Replacement release.** The existing `v1.0.3.0` page and all three download names stay in place. The desktop title and badge, Windows file and product versions, two plugin assemblies and both repository indexes use `1.0.3.1`. CN `2026.11.25.0000.0000`, API 15, revision `639333808554074749`. Blue pairs Dalamud `15.0.4.2` with build `3ef3eb46-474b-4e16-a2b1-8e2b2dd13d56`. Orange pairs Soil `26-12-18-02` and Dalamud `15.0.4.3` with build `571e7e6a-e2c8-45e2-b9f0-794159e162b5`. See the [player notes](../Tools/PracticeConsole/ReleaseNotes/1.0.3.1.txt) and [installation contract](DEVELOPMENT.md#desktop-release-notifications-2026-12-20-jst).

**Freeze and coverage.** The isolated source tree `bef8eadf868d7f0ae20419feb72a5d7f61308970` preceded the documentation update. The build inventory covers 3087 source entries and 825 frozen entries including the extracted shipping plugins, test binaries, feed descriptors and all three archives. Each runtime suite used the matching shipping DLL and loader. The [encounter core script](../Tools/encounter-validation/test-encounter-core.ps1) checked 106 groups with no missing manual cases. A prior test host exited after 237 cases. Its incomplete run is excluded from the results below. The full retry used the same binaries and selection. Focused cases overlap with the core suite.

| Suite | Executed | Passed | Failed | Skipped | Selection SHA-256 | TRX SHA-256 |
| --- | ---: | ---: | ---: | ---: | --- | --- |
| ControlBridgeTests | 143 | 143 | 0 | 0 | `unfiltered` | `E0B53D5D7C5F349D814F594E9EAD90F8D1D81D014A63F70505289C4ECB220D32` |
| Blue jobs and binding | 179 | 179 | 0 | 0 | `AEE599007D482E3069F68A566D25A2C8A0CB4E3D621C067E1529F63217276D9F` | `D48B2DBA787DB6849094628D73FF47F144FA8D78CBE3301BE0F76560E59EEF8D` |
| Orange jobs and binding | 179 | 179 | 0 | 0 | `AEE599007D482E3069F68A566D25A2C8A0CB4E3D621C067E1529F63217276D9F` | `0B23AED973DBEC665178950FBBC5D02619D4C00489C889AEB6D777407C8A91D0` |
| Blue encounter core | 899 | 899 | 0 | 0 | `C5E69183EA3E131EFE183241E3EA51EF3F6041D787B38C0DA1A410378D378CE2` | `7500983EBE41FAA9428451767B5FB1E67936DDB2077292522BAF198A4541081C` |

The focused selection covers Bunshin, Ley Lines, PLD, AST and NIN manual sequences, framework binding, manual recast, source recast recovery and manual routing. The bridge ran unfiltered. The full core selection is pinned by the script and filter hashes.

| Artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` | `D5E87A2928B62DD2AFA68EC319522FFCCFE7276256A1D48024FF6AED67C949D8` |
| `frozen-binaries.json` | `42015B01BC6B82DB5CE4E5B7618878604ACBB41E19538BC9B5EFB8C72258BF9C` |
| `src/Tools/encounter-validation/test-encounter-core.ps1` | `A7154768E6C2B7A127C6304FC4AC1B6F2CAF17F5A1945DA3850E55ED129D9542` |
| `tests/bin/ControlBridgeTests/release/ControlBridgeTests.dll` | `ACF707F08175003C9B83FF748C7C37A6C87199A8FCA900B08A7110431506219E` |
| `tests-blue/bin/AnoMech.Tests/release/AnoMech.Tests.dll` | `56636C12AECA414AABC0345212935437076E991B692EDC96364665A0493A8E4D` |
| `tests-soil/bin/AnoMech.Tests/release/AnoMech.Tests.dll` | `CD8CD0CDAECBD4E000A7D5A1DFCA5645339EDED7D0CDF8F4FB0C2DDF954DBFF4` |
| `tests-blue/bin/AnoMech.Tests/release/tataruhelper.dll` | `E4CE750A2A7D56892CEF63990662CC706DFEEA7701A745FD0BEF94356AE8FB12` |
| `tests-soil/bin/AnoMech.Tests/release/tataruhelper.dll` | `5DAE8EB3D11FE2EE93F7C4DC480BF523B2A4F8623B48BE558BF0DCD92127D7FA` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `F552E0979DC1A80B90B2E0DE792B907AFB332AB986A4BE981373060EB735590E` |
| `dist/Moniqi-Practice-Windows.zip` | `F1511622263200155B4AB325EE66DB93BD114726F3BC71F5D9D3B894E0D39917` |
| `dist/PracticeConsole/tataruhelper.zip` | `5B952258F0B75B7C1C81663D460CB78E965B63D05614E7A57D309623554A3B17` |
| `dist/PracticeConsole/tataruhelper-soil.zip` | `AFBD00A3E539D3D334C4979A64A83D552C147426CE60809FD6335E8F6E8CDE9F` |
| `dist/practice-updates/desktop/2026.11.25.0000.0000.json` | `23262CBDB6DA1B9C89BC31CF90AEAE8C84D0CC2D953E9530D8DFF919F270B0B6` |
| `dist/practice-updates/dalamud-repo.json` | `077D4A14A688360E96B34134F906F1E37720F908E79CC5456F0316662E94EC11` |
| `dist/practice-updates/dalamud-repo-soil.json` | `F06F9AC27526B682AC4AB6BE8851D55D191C4A9C95D182FEFCB7E4482326C163` |

**Update and loader checks.** In disposable directories, 101 update checks and 88 login and repair checks passed. The initial and patched 1.0.3.0 readers on both channels and the 1.0.2.0 reader installed the new bundle. Each run verified all 14 files, the selected plugin, previous working ID, disabled flag, settings and Dragonsong progress. A fresh process loaded the new executable without another update offer. The last public 1.0.3.0 desktop also completed `InspectUpdates` and `CheckAndUpdate` on each channel and requested restart. The Soil distribution preflight accepted the upstream release, framework list and launcher feed. The Soil settings reader and both framework loaders accepted the matching fixtures. No personal profile was installed or changed. Account login, user-specific third-party plugin startup and in-game effects remain unverified. The affected user's original loaded binaries are unknown.

### Tataru Helper 1.0.3.0 (2026-12-20 JST)

**Release identity.** CN `2026.11.25.0000.0000`, API 15, desktop revision `639333652469181542`. The Blue plugin uses Dalamud `15.0.4.2` and MVID `c229afcc-1aed-4e14-8f63-5ec40859f8e0`. The Orange plugin uses Soil `26-12-18-02`, Dalamud `15.0.4.3` and MVID `12daaeeb-ac24-4f3c-ab49-04b789e946bc`. The Windows ZIP contains both archives. The desktop selects the matching one for each isolated profile. Restart the practice client to load the new plugin.

**Scope.** The [release summary](../Tools/PracticeConsole/ReleaseNotes/1.0.3.0.txt) covers login profiles, shared job actions and equipment, Dragonsong practice, room connectivity and diagnostics. [Phase notes](DSR-REBUILD.md#latest-incident-corrections-2026-12-20-jst) document the evidence and timing estimates. Each P6 puddle appears about 1.2 seconds after its own share. Harmful contact starts at 3.8 seconds for the first and 2.75 seconds for the others. The guest preserves an in-place turn when the P7 actor loads late. The in-game panel can confirm the opening before the 15-second countdown.

**Verification.** Local receipts are under `Builds/TataruHelper-1.0.3.0/r4`. The freeze covers `2875` source inputs and `825` inventory entries. The release tree differs from the tested source tree `bdadfbb4d9761b9177cb318d0549fcbeee75df3d` only in four Markdown files and the corrected `MechanicTeachingTests.cs` fixture. No product source, archive or shipped DLL changed between checks. The primary encounter suite used the Blue DLL from the published archive, its matching framework and the installed CN game data. The [core selection](../Tools/encounter-validation/test-encounter-core.ps1) checked all 106 groups and every required manual case. The bridge suite ran without a filter.

| Suite and selection | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Control bridge, all cases | 143 | 143 | 0 | 0 |
| Encounter core, Blue, initial run | 895 | 887 | 8 | 0 |
| Complete teaching fixture after correcting the test, Blue | 42 | 42 | 0 | 0 |
| Complete teaching fixture after correcting the test, Orange | 42 | 42 | 0 | 0 |

**P1 teaching check.** The initial run expected every cone soaker at the same point. All eight role cases failed on the old horizontal coordinate. The documented practice route preserves four lanes. The revised test checks explicit offsets of 0.5 and 1.5 yards to either side, in opposite order on the two waves. It retains the 0.001-yard tolerance and checks every role against 70 assignments. After freezing the test-only change we reran `FullyQualifiedName~MechanicTeachingTests` on both plugin archives. The 853 unaffected Blue cases and the 42 corrected fixture results cover all 895 original case names with zero unresolved failures and zero skips. The original run and both reruns are listed separately to show the overlap. The initial Orange run with the obsolete assertion was stopped and is excluded from the counts.

**Room and framework checks.** In four two-process sessions each loader hosted once with plugin manifests and once with profile receipts. Both endpoints verified peer names, distinct release DLL checksums, both tank seats and scenario selection. The separate six-case P7 motion check overlaps the core. Orange was checked for loading, configuration and room interoperability. Full repeated encounter runs and supplementary room, relay and focused checks are outside these counts.

**Desktop checks.** The desktop passed 98 update checks, 74 profile and login preparation checks, 85 control client checks and 14 component transfer checks. The separate WPF preview passed 45 checks. The two framework loaders each resolved 4,935 plugin types. The Soil configuration and hooks checks passed. The public 1.0.2.0 desktop passed nine upgrade checks in an isolated directory, including unchanged settings, practice progress and loader identity. All 14 desktop files and all nine entries in each plugin archive matched. The three GitHub package mirrors in `e4f4cc1d` were downloaded and matched before the update feed changed.

**Additional checks.** The frozen job engine passed 33 conditional healing checks and nine Ninja mudra cases. With the staged offer, the 1.0.2 desktop detected the upgrade. Both 1.0.3 profiles selected their matching plugin without repeating the desktop update. None of the three isolated readers created a profile.

**Upgrade policy.** Direct upgrade support covers only 1.0.2 → 1.0.3. Earlier releases use the full Windows download. [REMOVED] Multiple generations of updater descriptors. The 1.0.0–1.0.2 readers share a static URL and cannot enforce the new rule individually. The root offer is a one-time copy for 1.0.2. Future official offers use the desktop subdirectory and declare their predecessor.

**Limits.** No live account login, native rendering or audio check, full live pull, physical multi-machine session, real router change or public IPv4 or IPv6 connection was attempted for this freeze. These checks do not establish that intermittent game exits have stopped. The staged files do not establish the version running in any installed profile.

| Artifact or filter | SHA-256 |
| --- | --- |
| Source manifest | `88B0CF8708942FA7F146F25831CA8FF197AACCCC93234A7D07C57A82A83117C7` |
| Frozen inventory | `879E12B3F26E008BA7CF9345746B32BB10FA72CF98BB4A961002F4038BA2FC20` |
| Windows ZIP | `28AE87749FD5A971E38ADCBE4BB6A78EAE666C0BBB2A7B78BC2371883E6963F6` |
| Desktop EXE | `288998EB4DE88045E350D09F4532CAAFEEF9B39E7F43C69920324DC256CB5523` |
| Blue plugin ZIP | `E13149E28D2A71809264A3F99AEA889BBAEC8AD3A4CF4384BC2CA1E6266F8EDC` |
| Orange plugin ZIP | `B229273F7A29B17BAF9899155D8C90A0AF1D4EBEAF20DF24B2F6702286DC8386` |
| Blue plugin DLL | `46E3812C0DADD88A7324169001DF082242CD99E3FC669A26148DF3CA7576C206` |
| Orange plugin DLL | `A352C8143FEEF2E0C5819239A691CB695551EF5B069E1024E21607173BCD9637` |
| Blue runtime test DLL | `3D1241B5BC16ABDC004228D4639D9DEC7F36EE584C7453715B8C20ECC246262E` |
| Orange runtime test DLL | `68008427556E8C04AAB2643A90D99FD70B6211B9A2D4585E1206B24673532F2E` |
| Bridge test DLL | `F75AEA612C7557E680E8AC22B0CFB3BD78653DB826C74D75BA136768861683A1` |
| Relay test DLL | `9C57575592E7C69F7E23DC68E530EE183451C72B4F8957FF51F3DA7ECEFC086B` |
| Control client test DLL | `6F6512A9E9AC27B3C7862C25969F29BFA9006A36FC0984E206EC53EF6AE07059` |
| Download test EXE | `64A63E11C22BBC85FF173F7C2CB327905A3A838369D49EEEA6C8EECA16D034F0` |
| Framework loader check DLL | `D68F55CC146BBD340797A64BC688D3BA0BE36D24BD4D8391951BD1D5D2874E9E` |
| Core selection script | `A7154768E6C2B7A127C6304FC4AC1B6F2CAF17F5A1945DA3850E55ED129D9542` |
| Core filter, Blue | `C5E69183EA3E131EFE183241E3EA51EF3F6041D787B38C0DA1A410378D378CE2` |
| Teaching source after correction | `0D3F1FB6EEAACE0C012F4218D0F6E0882ECAD071768C124DEEEA745862786A64` |
| Teaching filter, both loaders | `E88ABB93EC44FC46CB644B39CFEA2024AB7775829745E0757F2B2C7B3F6AFCF7` |
| Blue corrected test DLL | `255A9A76F006D201C25DC5B024A293606BDC0F91852CB59FABAE3F7E1B422713` |
| Orange corrected test DLL | `05217A9E6FB852273D4CC1EF197580E5848E43E261045F2CD6FBAFAF87116386` |
| Blue teaching rerun | `F499B13ED61DAD82042D49ABA2B362E8A8BA0D64F95D5CAE51F2FA3FB58E5592` |
| Orange teaching rerun | `FD66BC545C70DC53B09EDCAA0D3CCCFD63C838B5916965A105789762D57ED2EF` |
| Bridge results (unfiltered) | `F242456F87A63E0A8EF1C209B0C3B3CFFFE4AAA840073AB6BAF8A9CAE1EC86D5` |
| Initial encounter results, Blue | `4EAB36FDBDA2EA19F4EF1EE3A81C9BA301CB46B74F799B745FC13896B7EB096F` |

### Tataru Helper 1.0.2.0 (2026-12-19 JST)

**Desktop refresh, 2026-12-19 JST.** `r3` supersedes the original Windows ZIP on `v1.0.2.0`. Source and tag `ec9ce36f`, updates `49b366b5`, desktop revision `639332849527043053`. Windows ZIP SHA-256 `890797F993E4002FFB6739964DA85317381F47DE696497EDAAB527A896030483`. The original plugin archive and MVID below are unchanged. The latest public ZIP matched all 13 files. The commit-addressed offer and both mirrors matched. The branch URL initially returned the cached prior revision. Isolated first setup downloaded the framework and CN launcher, reused the system runtime and installed the bundled plugin. The previous 1.0.2 desktop applied only the desktop update in an isolated feed test. No local uninstall or live game test was performed. The refreshed desktop passed 78 updater, 27 package, 12 transfer and 131 bridge checks. The two launcher layouts matched in all 173 files. The original 893-case result below belongs to the unchanged plugin. A separate rerun was still pending at publication.

**Release identity.** CN `2026.11.25.0000.0000`, Dalamud `15.0.4.2`, API 15. The final desktop revision is `639332733792603394`. The `tataruhelper` plugin, test payload and desktop descriptor use MVID `ed63cce1-1a40-44ed-9759-cb7425301e61`. Players restart the practice client separately from the desktop. Match the plugin build ID before attributing a live observation to this version.

**Scope.** The [practice corrections](#practice-corrections-2026-12-19-jst) cover native marker input, phase layouts, countdown retention, shared opening selection, Ninja, medicine and Thordan. The [five-line update summary](../Tools/PracticeConsole/ReleaseNotes/1.0.2.0.txt) appears in the desktop, the CN offer and the first five lines of the GitHub release. Bundled notes stay readable offline and do not create a pending update. Custom sources have separate histories.

**Qualification.** `Builds/TataruHelper-1.0.2.0` contains the frozen runtime, bridge and selection script in `r1`. The final `r2` desktop uses the same nine plugin payload files, including the exact DLLs tested. The ZIP digest changed when repackaged. The only changes among the 95 desktop inputs were the message view, its formatting and the five lines of text. Both inventories (406 and 21 entries) were verified against 2,250 effective source inputs. The Git comparison also checks the equivalent LF form of CRLF files.

| Suite and selection | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `ControlBridgeTests.dll`, all cases | 131 | 131 | 0 | 0 |
| [Encounter core](../Tools/encounter-validation/test-encounter-core.ps1), all 106 groups with installed CN data | 893 | 893 | 0 | 0 |
| Practice corrections outside the core selection | 371 | 371 | 0 | 0 |

No named manual case was missing. Together the two runtime selections cover every case in the earlier 447-case development check. The supplemental selection excludes overlapping core cases. Source checks passed for nine Ninja mudra routes, 36 Bunshin scenarios and the 84 job and level action graphs. These checks have separate scopes.

**Desktop and upgrade checks.** The packaged desktop passed 78 update checks and 27 isolated package and profile checks. Separate readers passed nine checks each from 1.0.1 and 1.0.0, and four from 0.8.7. Both 1.0.1 readers, public and local, recognized the new desktop and plugin and displayed the five matching lines in the release fixture. The 1.0.2 reader showed no repeat offer. The isolated WPF preview passed 23 checks, including the 840 × 580 window, the offline state, history deduplication and busy-session deferral. These are overlapping checks. The preview has its own data directory.

**Publication and local update, 2026-12-19 JST.** [GitHub release](https://github.com/florence130/Moniqi.Practice/releases/tag/v1.0.2.0) and `main` matched `c1d895ff`. The `updates` branch matched `fc5c8504`. Both public archives, both content-addressed mirrors and both update indexes matched the frozen files. The local 1.0.1 desktop assembly selected both packages from the official feed. A local harness called its `EnvironmentInstaller.CheckAndUpdate` with that offer. Both downloads were new. After the desktop restart, the window reported 1.0.2. All 13 desktop files, the nine plugin payload entries, loader identity, login prerequisites and five unchanged settings or progress files were checked. The anonymous GitHub API returned a rate limit, so 1.0.1 received only the tag from the public redirect. The 1.0.2 reader retained all five bundled lines with no pending offer. Window interaction was unavailable. At 11:20 UTC the open practice client still reported 1.0.1 `4066ae10-7032-457d-8e46-77c2c5167c13`. Local receipt `Builds/TataruHelper-1.0.2.0/r2/release-and-install.json`.

**Limits.** The session checked before publication still ran 1.0.1. The release tests do not establish native rendering of the signs, waymarks or hotbar, medicine audio, Thordan's visible animation overlap or physical multiplayer. The P2–P7 Dragonsong ring radius remains an estimate. The checks did not include a stress run.

| Local evidence | SHA-256 |
| --- | --- |
| `r1/source-manifest.json` | `78198D70668CD18A0494BA28DD8F5FEF9D059E8DB21FF9FEC68F967DF128A4B4` |
| `r1/frozen-binaries.json` | `F318BED414AC19CC0154E801038D7799E2EB6F26333D86392514BE06973E7685` |
| `r2/source-manifest.json` | `D4871EF64450BEAC924399CD6694AC621DD1C08ABAB1ACC73E08A291E3F825BF` |
| `r2/frozen-binaries.json` | `5B561264E42A38C516A045D5006BA48BB40A8FE54A0A928D7E8F0172D55A343C` |
| `qualification/merged-inputs.json` | `E73E1D09714EE9F43137AEBD79BB8DEFD63CBB4B44F2401E4A23F58C0AF4ED51` |
| `r1/runtime/AnoMech.Tests.dll` | `5BEC5197A72042ACE86B480B912290973265ED4C6EBD5334F64B9F684D9B9D6C` |
| `r1/runtime/tataruhelper.dll` | `1FA92934D05BAE36227CC62FF859A39EE116316DD9213FB19F74271D980F55F2` |
| `r1/runtime/AnoMech.Relay.dll` | `A3C4E89A49BAADED08186538EDE3AA9561E1ED30D870DD6A10377EFCB32BD060` |
| `r1/bridge/ControlBridgeTests.dll` | `3B03BBC1AA14899B4CB4364A795B33658CC9566A3B75E821E13D6AD18330900A` |
| `r1/src/Tools/encounter-validation/test-encounter-core.ps1` | `A7154768E6C2B7A127C6304FC4AC1B6F2CAF17F5A1945DA3850E55ED129D9542` |
| `qualification/bridge/bridge.trx` | `79E8956B73E289F266CD46E36EEABCC90F3EA51F86EF860A64009947FDF0414E` |
| `qualification/core-cn/filter.txt` | `C5E69183EA3E131EFE183241E3EA51EF3F6041D787B38C0DA1A410378D378CE2` |
| `r2/src/Tools/verify-practice-update-check.ps1` | `83A31E6C32F82E00A98245BA5EA45E4735DC17FF779DBE67408D6802688B2A3D` |
| `r2/update-inspection/results.json` | `F2044B0FFDC3545B7A2DBECBE4E79AB08241DF853CDCF38EB993AAE567FE6F8D` |
| `r2/dist/PracticeConsole/MoniqiConsole.exe` | `108580E83FE9900472D9F6906ACFA135FA2FF83F47C2076FFDD33583591696E7` |
| `r2/dist/Moniqi-Practice-Windows.zip` | `27E142B54CC13B82A01A69E96535BF306C6C084E887F5F78F8EF17DD54391682` |
| `r2/dist/PracticeConsole/tataruhelper.zip` | `D9627A7D8529DE26A750D0394532C57B46FF7E3D004D131DD4E132774A3AB7C1` |
| `r2/dist/practice-updates/2026.11.25.0000.0000.json` | `E8E5F25FBA14E32ADE02FB8BF2FAB06662B585E8255FB33145F964ACC13B92FE` |
| `r2/dist/practice-updates/dalamud-repo.json` | `1BE76E491578DEFD2BB51A2C92BEFABEB74F4891AF7C2638CC34BAA4045B7A57` |
| `r2/release-notes.md` | `4382F5AEFB265C182584E4B9CA1B884B61F7CAE7F840F02CE31DA1BB655DC92B` |
| `qualification/core-cn/encounter-core.trx` | `F90943A730FB594A0DF514983826FDAF89FF38C2E4ED725DD12911C0771521CC` |
| `qualification/practice/filter.txt` | `61916982FB342DFFE49CD164D2B5640863A71D7925FE62EB7E44CAD06F40E4AA` |
| `qualification/practice/extra.trx` | `0622B173105E175246EC0B122D13F57B49FD27EB184E91FDFBC45608A842DA09` |

### Practice corrections (2026-12-19 JST)

**Local candidate.** Assembly `1.0.1.0`, desktop revision `639332715123046085`, plugin MVID `cb2a3d64-49f3-48bf-9cb4-458ab26e84a7`. At 10:07 UTC the practice bridge reported the public `4066ae10-7032-457d-8e46-77c2c5167c13` idle outside practice. The marker candidate on disk had a different identity. Compare the build ID when evaluating live reports.

- **Openings.** The desktop and in-game pickers share nine Dragonsong and six enabled Eden openings, plus any available resume entry. The runtime publishes its concrete resume ID for fixed-seed replay. The desktop follows an actual change of selection and keeps drafts during repeated polls. [REMOVED] Duplicate phase lists, the single-option strategy selector and the in-game speed row. The desktop keeps its speed controls. Offline WPF renders at widths 328, 458 and 550 include a compact button row, light and dark themes, separate resume grouping and wrapped help.
- **Waymarks.** Local entry previews the chosen layout before seating. P1 and P1.5 use `1 A B 2` north and `D 4 C 3` south, read west to east in the Moogle P1 guide at 04:37. The positions share the strategy's eight-yalm slash geometry. P2 through P7 use `A 1 B 2 C 3 D 4` clockwise from north, following P2 01:52 and P3 03:07. The 12-yalm radius is an estimate. A manual edit, including an explicitly empty layout, survives selection, countdown, combat and retries until exit. Untouched defaults follow the phase. The pull keeps signs on retained actors. A reset or actor replacement ends those assignments.
- **Ninja.** [REMOVED] The initial boolean `1` as the native Ten Chi Jin parameter. It occupied the first sign before any input. The tests inspect the first visible status 1186 slot, each replacement, all six orders at 90 and 100, one release per step, Doton and timeout. [REMOVED] The five-dot Bunshin display on the actor and its room sender. Status 1954 and the five independently settled strikes remain.
- **Medicine.** The installed CN ItemAction rows for 39727–39731, 49234, 49235, 49237, 49238 and 45999 use action 846, timeline 85 `normal/item_end`, hit 1875 and status 49. The shared source admits one presentation, supplies the 0.64-second delay, 30-second effect and 270-second cooldown, and snapshots the stat bonus. The quick button reads the model clock and rounds up to `m:ss`. The actual-gear guard checks ownership, source and full HQ parameter. Practice does not consume items.
- **Thordan.** [REMOVED] The duplicate scheduling path and the generic movement lock for 25535. The Ultimate End block starts this action and movement together at 21.84 seconds (P2 170.48), from `(0,-19)` toward `(0,-9)` at 4.3 yalms per second. The subsequent Broad Swing casts and cones keep their original timing and cast identity.

**Build evidence.** `Builds/FieldReview-20261219/dragonsong-openings/verified` contains the 2,248-input `source-manifest.json` (SHA-256 `BC313F15F251E04A64A75AE42138A19655EE6C7641080082C14A9409C8CAAB97`) and `frozen-binaries.json` (`EA6B800EDC4AC853513EF17966DCCBA967A6404D98A01103B7B2CEAE27A57526`). The package uses the tested plugin DLL `6DD43544B33D36C8A561DDEF3E976CD3705F15528045DEAABF5D9C2C1B941F87` and relay DLL `8F299B2C8B2989DA45ACDA9029932E440018CB281DD2C27AAB6A75828CA9B064`. The plugin ZIP is `8B73620FE45DB605678B84151065B8CEC2611A04F445CC6721ACEA8582621B04` and its matching desktop executable is `77B6064FA0E0EC696B52875D74245C30F291797738653C6BE4F0EEFD82790485`. All 85 desktop and shared protocol inputs matched the offline preview.

**Test migration.** The first runtime selection had 389 passes and one failure. Two fixtures still called the retired `HitSettlementFor` by reflection. [REMOVED] Those calls. `CreatePlayerModel` now checks the selected, direct-only and unselected player before the first NPC scheduler tick. `CombatSyncedJob.Settlement` checks independent periodic rolls for both seat types. The 21-job cases decode status 49 back to the expected HQ medicine, validate the numerical baseline and check that unselected equipped profiles carry no potion. All 46 targeted cases passed. This subset overlaps the final run.

**Final selection.** All 447 runtime checks and 131 control bridge checks executed and passed with no skips. The runtime filter `final/filter.txt` has SHA-256 `05DFBF5F2D2AF49DCB2BA7054B4EC4D16D6B6B36AEA30B3189203F9F8CCCB5B2`. `final/tests.trx` has `F2078CC493E73EC96639055A7C0A8341AAA578E58AEA416E1C7AC85D0CD23795` and `bridge/tests.trx` has `5BADE899C0CD1077959FA00E390D8484D7C678B3128C800EF25039A91A45D0E1`. The local check matched all tested plugin DLLs to the ZIP, all 30 frozen files to their inventory and both source trees to the input list. This was a focused development check.

**Engine checks.** `nin.log` records nine mudra sequences, `bunshin.json` records 36 shadow cases and `action-graph.json` records 84 job/level combinations with the generated bundle's matching SHA-256. All passed. The separate `verify-additive-rules.cjs` audit is blocked by missing historical Monk evidence, starting with `Builds/mnk100-readonly.json`. No historical inputs were reconstructed.

**Local installation.** `verified/before-install` retains the previous marker build's 13 desktop files, nine plugin files and installed release receipt. Replaced the plugin and relay DLLs, desktop executable and bundled plugin ZIP, then saved the matching receipt. A second process verified the new files, login readiness, preserved settings, bookmark and loader manifest. The public archive and feed were unchanged. No application was closed or restarted. The 10:10 UTC status still identified the public assembly, with no active run or room and no pending restoration.

**Field limits.** The fake client checks the published slots, action identity and motion coordinates. The WPF previews exercise the desktop controls in isolation. Native hotbar rendering, in-game marker persistence, medicine audio and animation, Thordan's visual overlap and physical multiplayer still require a matching loaded build.

### Manual practice markers (2026-12-19 JST)

**Local test only.** Same assembly version `1.0.1.0`, new desktop revision `639332627218830110` and plugin MVID `070835c3-e5df-44cd-94b2-2c8b3262e69b`. The public release, update feed and original Windows archive remain unchanged. Use matching builds for simulated rooms. No compatibility claim is made for a mixed-version room or an older external relay.

The original practice path could display a scenario preset and scheduled signs. Player edits from the native controls had no simulated owner for the response normally supplied by the game. [PracticeMarkerInput](../Native/Runtime/AnoMech/Core/Native/Implementations/PracticeMarkerInput.cs) observes field confirmation, the marker window and hotbar while the stay is isolated and ready. The existing isolation and ordinary action path stay intact. The field input uses zero as success. The SDK explicitly documents that convention for both clear operations. Placement and preset results still need native observation. Saved presets stay client-owned.

[SimWaymarks](../Native/Runtime/AnoMech/Core/Map/SimWaymarks.cs) keeps confirmed edits, including an empty layout, through pull and retry within one stay. A manual repeat still requests a display refresh. [SimParty](../Native/Runtime/AnoMech/Core/SimObjects/SimParty.cs) owns signs for both manual toggles and automatic assignments. Replacing, retiring, resetting or leaving clears the relevant signs. [Room marker requests](../Native/Runtime/AnoMech/Multiplayer/MultiplayerManager.Markers.cs) are scoped to a seat and pull. The host merges a single-slot edit during preparation and sends its accepted layout in order. Sign presentation reuses target control `0x1F6` with local remapping of the target and placer. Encounter lock-ons remain independent.

| Local file or inventory | SHA-256 |
| --- | --- |
| Source manifest, 2,245 inputs | `928F2445471098F6622136B7CC732FF2CE02DB5615365CAC1CBC2B0CC67B4445` |
| Frozen inventory, 406 files | `C731485BB6F2CD7A836429CCE76031E86A2AF03CCB59C24714416CFC90716FEC` |
| `tataruhelper.dll` | `6EF76D016480A29BF7AA3CB8B98B504E834D1F5BE20E5FA80C65FC1C46343492` |
| `AnoMech.Relay.dll` | `505967C0EEFAE415C436E3D39B521075A4C1788A6AD58644573FBC0DAED67C8A` |
| `tataruhelper.zip` | `C75A242F6728A97CAED42281B9699600BC0558EE6C168AA22710F75D15CD9923` |
| `MoniqiConsole.exe` | `D91180EA1226E8D7FD8D40B0E116E39540834D4D03AE5D04BF5B2246AE966390` |

**Checks.** The frozen runtime used the actual plugin and relay DLLs from the package. All 61 selected cases passed, including ten [local marker cases](../Native/Runtime/tests/AnoMech.Tests/Core/Game/PracticeMarkerTests.cs) and two [room cases](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/PracticeMarkerRoomTests.cs). All 127 bridge cases passed. Neither suite skipped a case. The earlier development build passed a separate, overlapping selection of 561 cases, including 500 deterministic in-memory stream cases. No live load test was run.

**Adjacent regression, 2026-12-19 JST.** The post-install selection passed 193 of 193 cases with zero failures and zero skips. The TRX names matched all 168 distinct combinations of 21 jobs, levels 90 and 100, and `ManualInput`, `ManualGroup`, `ManualArea` and `ManualRole`. The other cases covered two native boss-mod inputs, six manual seat replays, one resurrection input and 16 zone-entry conditions. The selection used the same frozen local candidate. In `Builds/FieldReview-20261219/markers/local1/adjacent`, `filter.txt` SHA-256 is `4346C48E29C33C47F50381FF4CC5EEBCC17784072D8470D2731DDF613FA81055` and `checks.trx` SHA-256 is `D346C3C8A19572042D9651A325839C797C1AD0DCEED045D60DB3AA1DE201AF97`. Keep these results separate from the earlier development selection.

**Deployment.** Backed up the previous 13 desktop files, nine plugin files and release receipt under `Builds/FieldReview-20261219/markers/local1/before-install`. Replaced the two DLLs, desktop bundle ZIP and executable, then saved the matching receipt. Repeated disk checks verified readiness, loader manifest, training progress, settings and the preserved public archive. No application was closed. At 08:06 UTC the live client still reported `4066ae10-7032-457d-8e46-77c2c5167c13` at the inn. A restart and visual confirmation remain pending.

**Field check.** After the user restarts the practice client, match the MVID. Before pulling, place and move A, remove one slot, apply a saved layout and clear it. Check that other slots remain intact. Select a simulated member, apply Attack1 twice in the native window, then use Ignore1 on the hotbar. Check a retry and exit. `[PracticeMarkers]` records readiness, entry point, sign or slot, native refusal and acceptance without actor identifiers. A recorded request alone cannot verify a visible change. Physical multiplayer remains unobserved.

### Tataru Helper 1.0.1.0 (2026-12-19 JST)

**Publication, 2026-12-19 06:50:51 UTC.** [Stable release v1.0.1.0](https://github.com/florence130/Moniqi.Practice/releases/tag/v1.0.1.0) and `main` point to `78b3e5f1d8809ad3f24a7ba8ffebd6b7ac27c90f`. The `updates` commit is `ee04eba5711d8624df289274f4b22328e5ac1b42`. Both the pinned and branch URLs served the same CN manifest and plugin repository after the public cache refreshed. Anonymous release downloads and their raw mirrors matched the Windows SHA-256 `7C1C791F997B4411F2D225D60AD89092DEC9407621802215D379CB9BC60CE133` and plugin SHA-256 `FA84009AB7BD322B367B1F14FA88E330C757BF228D310583E85B71FFA15508F9`. The installed desktop read the stable tag and offered no upgrade for the matching CN client on 1.0.1.0. The observations below about an unpublished package or an older running plugin describe earlier stages.

Installed local package `1.0.1.0` (desktop label `1.0.1`), desktop revision `639332519171196567`, plugin MVID `4066ae10-7032-457d-8e46-77c2c5167c13`. CN `2026.11.25.0000.0000`, Dalamud `15.0.4.2`, API 15. The desktop, update offer, plugin manifest and assembly agree on the version. The display name remains `塔塔露帮手`, the loader ID `tataruhelper` and the command `/tataruhelper`. Use the same build on each machine and restart the practice client before joining a room.

**Final qualification, 2026-12-19 JST.** The r2 desktop and the unchanged r1 runtime match 2,240 effective source inputs. The source comparison accepts Git line-ending normalization. Rechecked all 406 r1 and 21 r2 frozen inventory entries. The runtime, test assembly, bridge assembly and selection script digests appear below. Both suites used the frozen assemblies.

| Suite and selection | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `ControlBridgeTests.dll`, all cases | 127 | 127 | 0 | 0 |
| [Encounter core](../Tools/encounter-validation/test-encounter-core.ps1), complete selection with installed CN sheets | 871 | 871 | 0 | 0 |

The exact core `filter.txt` SHA-256 was `FB08558E10A480510E585CCA0E4DE2FE39BF5D045DF0483B3C57B6B51B1C95A6`. All 104 required groups ran and every named manual case was present. An earlier invocation without the CN sheet location was interrupted and produced no complete report. It contributes no cases. The focused and desktop checks below can overlap these results.

**Single-client smoke check, 2026-12-19 JST.** A restart replaced the old live build. The default control endpoint reported `1.0.1.0` and the expected MVID throughout a single logged-in session. At normal speed with invincibility off, the Lv.100 Ninja entered `training/close1`. One local model and one 50,000,000 HP dummy were present before and after a restart. The elapsed clock reset. In `dragonsong/DragonsongP1KnightsScenario` the prepared group had seven bots and a Lv.90 Ninja with 62,046 maximum HP. Switching AI off and back on retained the selected opening and roster. In `fru/FruP2DiamondDustScenario` the prepared group had seven bots and the Lv.100 Ninja with the original 128,181 maximum HP. All three exits cleared the simulated actors and returned to the inn. After settling, entry was available, the original job and level were active and no restoration was pending. No sampled runtime issue or faulted model appeared.

The desktop was open and the process-specific status request timed out. The default endpoint supplied the live observations above. The client log showed framework stalls of 2.78 s on initial dummy creation and 2.10 s on restart. Older logs contain similar stalls. Their cause remains open. No manual hit was observed. Neither duty was pulled. This sample does not establish combat handover, native rendering, eight-client behavior or load performance.

**Desktop r2 and local deployment, 2026-12-19 JST.** The message center reads stable releases and offers installation only after the CN manifest resolver finds a compatible package. The installed executable read public tag `v1.0.0.0` and found no upgrade. No release or feed was published. The packaged desktop passed 71 checks including a manifest change between inspection and installation, cross-window deduplication and 24-hour reminders. Separate overlapping fixtures passed 27 package and install checks, nine upgrades from 1.0.0.0 and four legacy updater checks. A separate WPF build with an isolated data path passed 16 offscreen checks with synthetic `v1.0.2.0` data. These covered deferred popups, the sidebar, history, long notes, the minimum window size and four palettes. The synthetic tag was never published.

The r2 build captured 93 desktop and updater inputs and reused the frozen r1 plugin. Repackaging changed the ZIP digest. All nine plugin payload digests and the MVID were unchanged. The deployment backed up the r1 desktop, Windows archive and receipt, replaced the three changed desktop files and Windows archive, then saved the new receipt. All 13 desktop files, installed plugin files, launcher prerequisites, preferences and progress were checked. The shortcut still points to `Builds/PracticeConsole/MoniqiConsole.exe`. No running application was closed or restarted. The default status endpoint reported offline `0.8.69.0` and the process-specific request timed out. No running `1.0.1.0` plugin was verified.

| Installed r2 item | SHA-256 |
| --- | --- |
| Desktop source manifest | `C4321159C71514BC349B5FDDFB876B3A6ECC0AAB3F9DF942C6EBC9E469D58855` |
| Desktop binary manifest | `1A8930AC95D6D768D5489E3D0A99FF74E2061CB4627349BCF6806D483EC67DF2` |
| `MoniqiConsole.exe` | `444A90D469BA60DF18C6E98D0A451FE8FE89595BA4FA7FC7874F2E31B7C8A029` |
| `Moniqi-Practice-Windows.zip` | `7C1C791F997B4411F2D225D60AD89092DEC9407621802215D379CB9BC60CE133` |
| `tataruhelper.zip` | `FA84009AB7BD322B367B1F14FA88E330C757BF228D310583E85B71FFA15508F9` |
| `verify-practice-update-check.ps1` | `EA330B69507A484E52F0377E87561D6F086368EE292D8C2159BB483797B82F19` |

**[DEPRECATED] Original r1 desktop, revision `639332487478891346`.** The following results belong to the original build before the message center. The runtime DLL is identical in r2.

The non-diagnostic build captured 2,236 inputs and froze 406 binary, test and distribution files. The package and runtime tests used the same plugin DLL. The working inputs, captured inputs, two local mirrors and frozen files matched after the focused runs. `Builds/Moniqi-Practice-Windows.zip` was replaced with the verified Windows archive. Its previous contents were backed up outside the distribution.

| Check | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Room ownership, AI handover, shared results and cleanup | 20 | 20 | 0 | 0 |
| Late peer in Dragonsong P3, P4.5, P6 and P7 | 4 | 4 | 0 | 0 |

Both selections used the frozen runtime test settings and zero NUnit workers. The first included two simulated eight-seat openings. Neither run measures native graphics, live network performance or a full clear.

<details><summary>Focused VSTest filters</summary>

```text
FullyQualifiedName~AllSevenGuestsKeepTheirOwnModelWhenControlChanges|FullyQualifiedName~OwnerHostAndObserverSeeOneSummonHelperAndOnePlacement|FullyQualifiedName~DelegatedNavigationUsesLocalInputAndTheHostOnlyFollowsReportedPositions|FullyQualifiedName~BlackestNightUsesAbsoluteHpAcrossTheRoomAndTriggersOnlyItsOwner|FullyQualifiedName~ALocalSpellNeedsOneRecipientDecisionAndOneSharedRevival|FullyQualifiedName~TheNextPullReusesTheSeatWithoutAnOldJobOrProtectionLease|FullyQualifiedName~EdenDelegatedPeerRunsExistingFruAiLocallyAndHostStopsBot|FullyQualifiedName~SamuraiReactsToOneHostConfirmedHitWithoutApplyingTheDamageAgain|FullyQualifiedName~SharedMaximumUsesOneLeaseAcrossTwoOwnersAndControlChanges|FullyQualifiedName~OldEncounterResultsCannotHitAReusedEnemyOrConsumeTheCurrentReceipt
FullyQualifiedName~DragonsongKeepsItsOpeningOnALatePeer
```

</details>

The automatic update script passed 44 checks. Separate .NET Framework fixtures passed 27 package and installation checks, nine upgrade checks from the published 1.0.0.0 Windows archive and four 0.8.7.0 updater checks. These checks overlap. All 13 desktop files matched after self-update. The 1.0.0.0 fixture retained the plugin ID, disabled flag, settings and Dragonsong progress across upgrade and repeat installation. The nested archive contained the nine expected plugin files.

| Frozen item | SHA-256 |
| --- | --- |
| Source manifest | `94B52AD9D634435ECE14F1814D446DEE81F0A5375E080C1A3680D85533E78AE6` |
| Binary manifest | `08C8C0691DB5227EEE52A94B5AE9C7A132526739E0F8F5C89B9EC386BC46D1A6` |
| `tataruhelper.dll` in package and runtime tests | `39B1D0CF59FA22EBFDB1B68A2F20B03FDB820ECB0D69C160C2A2A4F23ECE4AA5` |
| `tataruhelper.zip` | `C2B331AD5C1F9C70790A04D13EC7A2A1B931DC22814120C8C9A8BDBAF09D1A0D` |
| `Moniqi-Practice-Windows.zip` | `2CD9EEAA788B8EC83A2A3AEDD7DD1EF904A14BECF19E08DFA12BDF64DE7B4BC7` |
| `MoniqiConsole.exe` | `FCCC95A7BC85F659B3CDE1A45365B612A72475960078DE332975CA665CF0F9EF` |
| `AnoMech.Tests.dll` | `DE4084F21C8CE1DC8E788411E7F65BA95CD3777C329747FB1E6C93FCC7FD28C2` |
| `ControlBridgeTests.dll` | `9AD7FDD2AB6A0E8D5EFDB722632C7B6D2B6064FD4EF74CE3114F6DD15506BDB2` |
| `test-encounter-core.ps1` | `F6290109BF089FBE03FE09817CC64489B9EFD0E4BF67643A024CA76D1FDD59AC` |
| `verify-practice-update-check.ps1` | `AEA572098E522C89E79F5E5FABC2BD4818042C80E95CDC1F28DBAF975FB8BA22` |

Before local installation the receipt was `1.0.0.0` / `fdd63f50-139e-4eae-9a8d-4d6f657fc381`. The r1 installation then verified 13 desktop files, nine plugin files, loader identity and enablement, preferences, progress and login prerequisites. The observed offline status remained `0.8.69.0` / `7a892c7b-71a1-4369-9e1a-ce87e925d780`. Full release qualification and publication remain separate.

### Tataru Helper 1.0.0.0 (2026-12-18 JST)

Release `v1.0.0.0`, revision `639331679039503691`, MVID `fdd63f50-139e-4eae-9a8d-4d6f657fc381`. CN `2026.11.25.0000.0000`, Dalamud `15.0.4.2`, API 15. The manifest, assembly, installed directory and index agree on `塔塔露帮手` and `tataruhelper`. The primary command is `/tataruhelper`. [DEPRECATED] The `Moniqi.Practice` loader identity is retained only in upgrade inputs. The Windows executable and `/moniqi` alias remain compatible.

The non-diagnostic build froze 2,222 source files and 406 build, package and test files before qualification. The source capture includes six unrelated recorder files and a workspace instruction file. These are outside the application build. The 2,215 other files matched the release index, allowing Git line-ending normalization. Both freeze inventories were checked again after the suites. The original interrupted core run had no TRX and contributes no counts. Its replacement used the same frozen binaries in a new results directory. Tests ran with one test host at a time.

| Suite | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| ControlBridgeTests, unfiltered, NUnit workers 0 | 127 | 127 | 0 | 0 |
| Encounter core, checked fixture and manual-job inventory, NUnit workers 0 | 842 | 842 | 0 | 0 |
| Opening, shield and room supplement, runtime test settings | 20 | 20 | 0 | 0 |

The selections can overlap. The package installer passed 27 isolated deployment and migration checks, including identity retention, progress, configuration type, repair and repeat installation. Four more checks used the published 0.8.7.0 Windows reader and updater against the new offer. All 13 Windows files matched after self-update. These checks used .NET Framework fixtures. The separate PowerShell updater script was not counted.

| Frozen item | SHA-256 |
| --- | --- |
| Source manifest | `06CE1146CE15F4B0F2488A290247952773616C4BD587DBFCE2753E46F80E3A66` |
| Binary manifest | `4C5297E5E6E4012E6943A9E39B04A8CE223F815BB92C5673252960FA130A3666` |
| `tataruhelper.dll` in package and runtime tests | `1341BA39DFD088878026D9984237AA085E4A23432DB8CA2175C0474FB3C9CB2A` |
| `tataruhelper.zip` | `2B699E591D90E53BB97E8C0CE18FF775B8447DE404112483C5E9C018CC6C7EA9` |
| `Moniqi-Practice-Windows.zip` | `7B21270988D8C1099CB76587A7A11F42F0B31F689D7557902C6006B39DAE1E34` |
| `MoniqiConsole.exe` | `35552470ACF8CBEC02E14B3DE26E17F55E614E4F063CC770A2B5100ACFE82CE2` |
| `AnoMech.Tests.dll` | `6D712BC2965E9ADFE6D6D728F547F0A06947EA55758329D15E751C273517A90D` |
| `ControlBridgeTests.dll` | `08F5918ADB826B8505FF713B934FA27D2BAE14E0072957180144C72798CDC244` |
| `test-encounter-core.ps1` | `F6290109BF089FBE03FE09817CC64489B9EFD0E4BF67643A024CA76D1FDD59AC` |

<details><summary>Exact VSTest selections</summary>

Bridge used the whole assembly. Encounter core used the following filter.

```text
FullyQualifiedName~TrainingUnificationSmokeTests|FullyQualifiedName~EncounterPresentationTests|FullyQualifiedName~EdenControlTransferPreservesTheSeatAndMedicineCooldown|FullyQualifiedName~DragonsongHandoverFinishesAnAcceptedCastOnItsOriginalOwner|FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~CombatManualFollowupTests|FullyQualifiedName~ManualRecastTests|FullyQualifiedName~IndependentArenaRunsTheSelectedBardThroughItsSongCycle|FullyQualifiedName~SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach|FullyQualifiedName~NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition|FullyQualifiedName~PartyCastObservesDisplacementWithoutNavigation|FullyQualifiedName~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling|FullyQualifiedName~EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines|FullyQualifiedName~CombatDsrLeyLinesTests|FullyQualifiedName~BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd|FullyQualifiedName~BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter|FullyQualifiedName~BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease|FullyQualifiedName~BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs|FullyQualifiedName~BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand|FullyQualifiedName~TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline|FullyQualifiedName~ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff|FullyQualifiedName~BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont|FullyQualifiedName~ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast|FullyQualifiedName~SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel|FullyQualifiedName~BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty|FullyQualifiedName~SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge|FullyQualifiedName~SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand|FullyQualifiedName~BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks|FullyQualifiedName~DancerCanSpendOnlyOneDawnPerTechnicalFinish|FullyQualifiedName~DancerTwoTargetFillerRespectsTheActiveCombo|FullyQualifiedName~DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton|FullyQualifiedName~OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets|FullyQualifiedName~MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry|FullyQualifiedName~ContinuousP5KeepsTheGaugeEarnedInRescue|FullyQualifiedName~LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan|FullyQualifiedName~EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|FullyQualifiedName~EquippedDefenseReachesItsRecipientAndExpires|FullyQualifiedName~EquippedAlternateUsesItsOwnRepeatedAttacks|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak|FullyQualifiedName~PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora|FullyQualifiedName~ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady|FullyQualifiedName~CombatPositionalTests|FullyQualifiedName~PositionalPotencyRequiresTheRealComboForItsComboTier|FullyQualifiedName~FangAndClawGetsItsFlankPotencyWithoutAPose|FullyQualifiedName~Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth|FullyQualifiedName~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|FullyQualifiedName~SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence|FullyQualifiedName~CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts|FullyQualifiedName~CnConditionalReaperKeepsEnhancementSeparateFromBase|FullyQualifiedName~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|FullyQualifiedName~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|FullyQualifiedName~CombatAttributeTimelineTests|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~ConfirmedEnemyDamageTests|FullyQualifiedName~NpcHealingClosedLoopTests|FullyQualifiedName~OwnedShieldIncomingIntegrationTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~NativePercentBarrierTests|FullyQualifiedName~DragonsongAudioMotionTests|FullyQualifiedName~DragonsongPhaseEndingTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~BgmPlaybackReadbackTests|FullyQualifiedName~OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots|FullyQualifiedName~AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext|FullyQualifiedName~JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot|FullyQualifiedName~FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses|FullyQualifiedName~RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|FullyQualifiedName~EquippedDragoonUsesOneClockAndDropsRetiredTargets|FullyQualifiedName~DueSwingStillHitsOnceThenUsesTheFullWeaponDelay|FullyQualifiedName~ManualSwingsStartStopAndResumeWithOrWithoutAnOpeningButton|FullyQualifiedName~EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss|FullyQualifiedName~SummonerPhysickIsScopedToOwnedNumericSessions|FullyQualifiedName~SummonerPhysickHealsOnlyTheSelectedAlly|FullyQualifiedName~GuestPhysickReleasesOnceOnTheSelectedHost|FullyQualifiedName~CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime|FullyQualifiedName~EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss|FullyQualifiedName~AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments|FullyQualifiedName~SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps|FullyQualifiedName~EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton|FullyQualifiedName~EquippedDancerCompletesPresentedStepsAndHitsBothOriginals|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle|FullyQualifiedName~SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah|FullyQualifiedName~BothCrystallizeWingsConsumeBarriersAndHealthAtImpact|FullyQualifiedName~HallowedWingsHitsOnlyItsHalfAfterTheTankDrag|FullyQualifiedName~SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn|FullyQualifiedName~BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~ManualDragoonSurvivesCrystalRays|FullyQualifiedName~EdenBoundaryChecksDancersClientContact|FullyQualifiedName~AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps|FullyQualifiedName~BlastburnEndsTheApproachWhenItDisplacesThePlayer|FullyQualifiedName~AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet
```

The supplemental opening run used the following filter.

```text
FullyQualifiedName~ClientBridgeWindowTests|FullyQualifiedName~PracticeOpeningTests|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~CombatShieldRetirementTests|FullyQualifiedName~MissingOpeningShieldCannotDelayTheCountdownOrCreateFakeEffects|FullyQualifiedName~OnlyHostCanPullAndWipeRearmsBothSeats
```

</details>

Local deployment verified nine plugin files and 13 Windows files together with loader identity, preferences, Dragonsong progress and login prerequisites. The existing inn session remained open. Running identity after disk installation was `0.8.69.0` / `7a892c7b-71a1-4369-9e1a-ce87e925d780`. The live observations below belong to the opening candidates. A first load of 1.0 and physical room playback remain unverified.

**Publication, 2026-12-18 JST.** GitHub published [塔塔露帮手 1.0](https://github.com/florence130/Moniqi.Practice/releases/tag/v1.0.0.0) at 16:02:20 JST. The source and tag resolved to `12dfa22ffec64618a0311f3c86ad45b45a78a787`. The update branch resolved to `c9d7d59c6e6183821a1690a50dbac335e7c1cfe2`. Anonymous retrieval confirmed the public latest release with both draft and prerelease flags off. Both release downloads and both package mirrors matched the frozen SHA-256 values. The pinned and branch versions of the CN offer and Dalamud index matched the frozen files. The old top-level offer supports migration. The current offer and plugin index identify version `1.0.0.0`.

### Practice opening, controls and uncertain hits (2026-12-18 JST)

- **Installed opening candidate**, 0.8.69.0, revision `639331640863213142`, MVID `89a893cc-cd63-48c6-9fa1-63fd5b785ea9`. The 2,192-input package passed 17 focused checks. Plugin SHA-256 `D3DD48A820DF422AB899E0787F0EC79E0D0BBDF237582E8F3996198498FD35B7`. The matching loaded client entered Dragonsong P3 on eight seats. The player synced from Lv.100 to Lv.90 and waited over 15 seconds with elapsed time zero. Native icons, gold countdown text, five audible beats, start notices, boss movement, casts, effects and damage appeared. After more than 110 seconds, manual return restored the selected P3 entry, eight seats and a zero clock. Exit restored the inn job, level, HP, normal speed and disabled overrides. No pending restoration remained.
- **Installed panel correction**, 0.8.69.0, revision `639331653890557867`, MVID `7a892c7b-71a1-4369-9e1a-ce87e925d780`. Plugin SHA-256 `3FF16CA30F59D408D1EF34754C6048AF464254A55AA80CA378B90C2D08353F82`. The 2,193-input build passed 20/20 focused checks including the preceding selection. All nine plugin files, 13 desktop files and the practice shortcut were checked. The reloaded inn reported this MVID and a visible panel. The P3 run above used the preceding build.
- **Additional single-client observations, 2026-12-18 JST, 16:09–16:18.** The panel correction stayed loaded while 1.0 was on disk. With invincibility off, the P3 run switched from AI to manual. An unfilled dive tower at about 47.6 seconds killed party members. Without a restart command the client returned to P3 with eight seats, elapsed zero, waiting for pull and no countdown. The P7 pull showed different Dragon-king poses, a first Akh Morn's Edge cast, a bright impact and damage text. Confirming return after the first sequence rearmed P7. The P4.5 sample showed Pure of Heart and the spear, the rescue transition and P5. No actor anomaly was apparent in those samples. The close camera and effects obscured some actors. These observations do not establish continuous playback, reproducibility or a peer result. The inn then showed the original level 100 Ninja and 128,181 HP. The bridge reported zero practice actors, no pending restore, speed 1, personal AI off and invincibility off. All 22 deployed files passed another check. No game restart occurred.
- **Bookmark boundary.** The installer copied the P4 Dragonsong bookmark before the additional observations. The old process later saved P5 in its own profile during the rescue recording. The 1.0 profile retains the pre-recording P4 bookmark. No progress file was overwritten to reconcile those two snapshots.
- [DEPRECATED] The following development-only status predates both installations.

- Working tree only. Release compilation completed for the runtime test target and the desktop console. The final focused run passed 63/63 with one test host. This is not a release freeze.
- Covered a missing party shield at pull time, a failed per-recipient absorption quote and commit, exact owned HUD reconciliation, retention of uncertain executions, and refusal of an unknown HUD-only vital change without disabling the whole job.
- The simulated host and peer waited through an idle interval, rejected a guest start and a duplicate host click, counted down once, wiped, returned to a new pull with the same selected entry, and stopped during preparation. Cases covered Dragonsong P1 and P3. An Eden P4 local case cancelled and restarted at half mechanic speed with a real-time countdown.
- Native timer ownership was checked on an isolated SDK structure. Local CN sheets and icon path existence were inspected without packaging game assets. The development checks alone did not establish live visuals, audio, actual wipe placement or physical host/guest playback.

### Party list enmity (2026-12-16 JST)

Development snapshot `Builds/PartyEnmity-20261216/r6/`. Dragonsong and Eden expose each selected original boss's current holder without assigning a new tank. The remaining living members are sorted by tank priority, descending phase damage excluding limit breaks, then seat. Only the first rank has a full bar. Subsequent ranks are simulated, with no measured threat percentages. The room host sends seat order per enemy. Peers resolve their own selection. The native array test covers reordered rows, missing leader and restoration. Scenario and room tests cover separate bosses, Provoke, death, allies and encounter end.

The Release builds compiled with zero errors and 16 runtime/test warnings plus one bridge warning. The source manifest covers 1995 inputs. The frozen copies and hashes were checked again after the serial runs. At audit, 15 other working files differed from the freeze. The paths are recorded in `post-verification.json` (SHA-256 `40A7622F7A5234C5D39E108928BB6301C76476AD9BA304BE66916476E14CF4E9`). These tests cover only the frozen inputs. This snapshot was not deployed. Live client rendering, a full clear and the separately installed console package remain outside these results. In the client, check A and 2–8 with each knight selected, change tanks, switch to an ally, then end the run and check that the normal list returns.

| Frozen input | SHA-256 |
| --- | --- |
| `source-manifest.json` | `97C8D0B804DC7C6679FA0C8C0E2D489AA7E4C22D834DE5729136FB7A635A49F8` |
| `runtime/Moniqi.Practice.dll` | `18054703C5415B7D4D8A760568EC59D41379C63EF58A67C875810CA2211E02CD` |
| `runtime/AnoMech.Tests.dll` | `9947945B35BEA0C87222AE57C86ADAF0141C1A617E38B2CADB144A1949454477` |
| `runtime/AnoMech.Relay.dll` | `1B4C4C0046F7006DD45EF0D5A3517BEC5C0D86121CC0784B46D245C2EF28D714` |
| `bridge/ControlBridgeTests.dll` | `5B2A1778E391D6362D474EF772FD27250E951D757FF0FC76E44AB7CB8802FF44` |
| `src/Tools/encounter-validation/test-encounter-core.ps1` | `EA912A9E147FDA791CAB5F9F1E0E8A53AD2395ED323AB5C114413CE6BCF8674A` |

| Result | Executed | Failed | Skipped | SHA-256 |
| --- | ---: | ---: | ---: | --- |
| `targeted/test.trx` | 20 | 0 | 0 | `BFB23C9A98043C9920EDEAC55B5C97716E2DAF042A2BD44E0C79A66509C04A6D` |
| `bridge-tests/test.trx` | 127 | 0 | 0 | `512796EFA54FD8FCD018A6C3DAC3F11480568D1F1E4467C51F5F2E97AB362651` |
| `core/encounter-core.trx` | 564 | 0 | 0 | `216EE309B1B49238AEEE4E668443766FBE3565591A254779C08580FBB9F64695` |

The focused selection in `targeted/filter.txt` has SHA-256 `3B85CC02101F177E9D180910AA2723C31250F57E26BC8F55AA338EC6F54801FA`. `ControlBridgeTests.dll` ran unfiltered. The frozen `test-encounter-core.ps1` used all 92 selectors in `core/filter.txt` with SHA-256 `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`. Its `core/regression.json` has SHA-256 `75AA1141BA8F2DD04EB46EEB8A1A93EFEBC726F4147CE6A74E2A50B912EAC21F`. Each invocation used `NUnit.NumberOfTestWorkers=0`. Counts overlap across runs.

<details>
<summary>Exact focused and encounter filters in run order</summary>

```text
FullyQualifiedName~PartyEnmityRowsTests|FullyQualifiedName~PartyEnmityFollowsEachKnight|FullyQualifiedName~DragonsongP6PresentationTargetTests|FullyQualifiedName~ProvokeReceiptsReject|FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~PracticePresentationTests|FullyQualifiedName~FruPandoraSupportTests|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~EquippedKitWeaponUsesOneClockAndDebitsOnlyItsCurrentOriginal
FullyQualifiedName~IndependentArenaRunsTheSelectedBardThroughItsSongCycle|FullyQualifiedName~SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach|FullyQualifiedName~NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition|FullyQualifiedName~PartyCastObservesDisplacementWithoutNavigation|FullyQualifiedName~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling|FullyQualifiedName~EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines|FullyQualifiedName~CombatDsrLeyLinesTests|FullyQualifiedName~BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd|FullyQualifiedName~BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter|FullyQualifiedName~BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease|FullyQualifiedName~BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs|FullyQualifiedName~BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand|FullyQualifiedName~TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline|FullyQualifiedName~ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff|FullyQualifiedName~BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont|FullyQualifiedName~ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast|FullyQualifiedName~SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel|FullyQualifiedName~BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty|FullyQualifiedName~SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge|FullyQualifiedName~SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand|FullyQualifiedName~BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks|FullyQualifiedName~DancerCanSpendOnlyOneDawnPerTechnicalFinish|FullyQualifiedName~DancerTwoTargetFillerRespectsTheActiveCombo|FullyQualifiedName~DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton|FullyQualifiedName~OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets|FullyQualifiedName~MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry|FullyQualifiedName~ContinuousP5KeepsTheGaugeEarnedInRescue|FullyQualifiedName~LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan|FullyQualifiedName~EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|FullyQualifiedName~EquippedDefenseReachesItsRecipientAndExpires|FullyQualifiedName~EquippedAlternateUsesItsOwnRepeatedAttacks|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak|FullyQualifiedName~PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora|FullyQualifiedName~ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady|FullyQualifiedName~CombatPositionalTests|FullyQualifiedName~PositionalPotencyRequiresTheRealComboForItsComboTier|FullyQualifiedName~FangAndClawGetsItsFlankPotencyWithoutAPose|FullyQualifiedName~Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth|FullyQualifiedName~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|FullyQualifiedName~SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence|FullyQualifiedName~CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts|FullyQualifiedName~CnConditionalReaperKeepsEnhancementSeparateFromBase|FullyQualifiedName~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|FullyQualifiedName~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|FullyQualifiedName~CombatAttributeTimelineTests|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~ConfirmedEnemyDamageTests|FullyQualifiedName~NpcHealingClosedLoopTests|FullyQualifiedName~OwnedShieldIncomingIntegrationTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~NativePercentBarrierTests|FullyQualifiedName~DragonsongAudioMotionTests|FullyQualifiedName~DragonsongPhaseEndingTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~BgmPlaybackReadbackTests|FullyQualifiedName~OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots|FullyQualifiedName~AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext|FullyQualifiedName~JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot|FullyQualifiedName~FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses|FullyQualifiedName~RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|FullyQualifiedName~EquippedKitWeaponUsesOneClockAndDebitsOnlyItsCurrentOriginal|FullyQualifiedName~EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss|FullyQualifiedName~CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime|FullyQualifiedName~EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss|FullyQualifiedName~AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments|FullyQualifiedName~SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps|FullyQualifiedName~EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton|FullyQualifiedName~EquippedDancerCompletesPresentedStepsAndHitsBothOriginals|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle|FullyQualifiedName~SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah|FullyQualifiedName~BothCrystallizeWingsConsumeBarriersAndHealthAtImpact|FullyQualifiedName~HallowedWingsHitsOnlyItsHalfAfterTheTankDrag|FullyQualifiedName~SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn|FullyQualifiedName~BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~ManualDragoonSurvivesCrystalRays|FullyQualifiedName~EdenBoundaryChecksDancersClientContact|FullyQualifiedName~AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps|FullyQualifiedName~BlastburnEndsTheApproachWhenItDisplacesThePlayer|FullyQualifiedName~AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet
```

</details>

Earlier diagnostics are separate. The overly broad r2 discovery run was interrupted at 202 executed, one failed and zero skipped. The lone Gunbreaker shield case passed in isolation on r5 (`FullyQualifiedName~ActualPlayerRequestSequenceAppearsOnlyOnSingleCompositeRelease`, 1/0/0). Reproduction under the original order remains unconfirmed. Both r2 and r3 focused runs were 18/1/0. The P6 test now checks the friendly actor after both dragons die and scopes spawn records to that interlude. The interrupted r4 core run was 89/2/0. Both cancelled Ley Lines cases now require rejection of late completion. The full r5 core run was 564/2/0. The Samurai test checks a single input marker followed by one hit with Fuka and no repeated request number. The concurrent Dragoon test update checks that the AI kit yields swings to the manual model. Both r4 and r5 passed their focused (18/0/0) and bridge (127/0/0) runs. These diagnostics changed no job settlement rules.

### Manual combat development checks

### 2026-12-19 JST — local room ownership and shared settlement, working tree only

- [REMOVED] Host rotation and job reconstruction on a declared guest's controller change. The verified room hello reserves each player's seat before party construction. Dragonsong Lv.90 i605 and Eden Lv.100 i735 use the same local player model across manual and AI control. The host publishes encounter assignments, validates results, applies shared HP and runs unclaimed NPCs. A controller change cannot start a second job. See [current room ownership](ROOM-LOCAL-OWNERSHIP.md#current-ownership) for the compatibility boundary.
- The eight-seat simulations run through 32.8 seconds with 35 ms uplink, 45 ms downlink and 10 ms downlink jitter. All seven guests switch twice. The checks compare each model by reference, match each guest's reported damage with the host meter and reject a second host job or `SeatInputsMessage` stream. Separate cases cover manual steering, cast completion across a switch, medicine, a new pull, a lost batch and cleanup.
- Only the host spends exact barrier HP. The Blackest Night cases leave 37 HP under a zero-percent display, then apply a hit of 58. The remaining 21 reaches HP and one break returns Dark Arts once. Haima replaces a consumed layer without renewing its deadline. The same owner and life checks cover party resources, raises, temporary maximum HP, Mantra, tank protection and the original P4.5 rescue target.
- Before the ordering fixes, four of five cases in `room-order-before-40.trx` failed. An invalid HP delta could spend the next result identity. Delayed protection and a lethal hit followed by a heal in one batch could lose a Dark Knight transition. Validation now precedes deduplication, protection is checked at impact and local transitions are published in order. The protocol test also checks its peer-message inventory against both the actual message types and the relay. The relay allowlist did not change.
- In `room-views-before-43.trx` the host missed a guest's Carbuncle in both duties. The next run exposed an Eden field withdrawal during teardown. The owner now publishes confirmed placements and summon changes through the existing ordered stream. Three-seat checks compare pet identity, helper counts, Asylum placement and removal, and Bell detonation. They replay duplicate, obsolete, wrong-life and invalid pet updates. A display mirror has no job or damage authority.
- The P5 `UnbrokenChainKillsBothEnds` fixture previously moved the caster back after the tether had already stretched beyond 32 yalms. The fixture now sets the knockback direction at 38.8 s and checks Burning Chains at 41.6 s before asserting both deaths. The encounter's break rule is unchanged.
- [DEPRECATED] Before the Sprint fix, `tataruhelper.dll` had SHA-256 `AEE2B63A840D135FB0CA4624BE16CDC46CEAC2383A5056085E760C02B66A148A` and `AnoMech.Tests.dll` had `A0817D29BCCE8116DD2082EE4E5DDE49749FBAF08132873BC51157892DE7ED6F`. `room-views-46.trx` passed 13/13 and `room-final-47.trx` passed 125/125 with 126 distinct IDs across both. `room-final-core-48.trx` passed 371/374 with three failures and no skips. Disabling automatic rotation had also suppressed an explicit offline NPC Sprint, bypassing resurrection status validation. The corrected guard checks the room seat before declining the request. The navigation test now also issues a direct host Sprint request before the owner's first release.
- Local Release build after the Sprint fix, packaging disabled, one test host and `NUnit.NumberOfTestWorkers=0`. The plugin and test directories both contained `tataruhelper.dll` with SHA-256 `7CAFF5EBFA046A574E7CD576CD1E8ECABE072B1FB1A25A23CCCED91AF50B0250`. `AnoMech.Tests.dll` had SHA-256 `B53AA79E3024784217583026FADBB1E8291904F6E5E55796504BE8788DA878F9`. The build completed with zero errors and the same 16 warnings outside the changed lines.
- `room-final-input-49.trx` passed 156/156. The 63 consecutive-input cases sample two presses per job for all 21 jobs in Lv.90 training, registered Lv.100 training and Eden. Other checks include interrupted or replaced inputs, Ley Lines, resurrection feedback, mitigation, fairy timing and unchanged behavior outside the selected contracts. This does not exercise every action in each job.
- `room-sprint-and-core-50.trx` passed 135/135. All six offline NPC Sprint cases passed, including the three failed IDs from `room-final-core-48.trx`. The guest navigation case checks that the host cannot directly grant Sprint, the owner spends it, manual movement takes priority and an old pose cannot move the seat. The focused selection also covers exact barriers, incoming damage, P1 preparation, P4.5 rescue, P5 chains, Eden support and practice openings.
- `room-ownership-and-playback-51.trx` passed 147/147. It repeats every ID from `room-final-47.trx` and adds 22 compatibility cases for input identity, re-entry, queued placements, casts, healing, summons and replay. The 84 legacy guest opener combinations passed in the earlier `room-fallback-22.trx` and were outside this final selection.
- The three post-fix runs executed 438 cases with **437 distinct passing test IDs, zero failures and zero skips**. Only `DelegatedNavigationUsesLocalInputAndTheHostOnlyFollowsReportedPositions` ran twice. The earlier 374-case selection was sampled again at the affected boundaries. Counts from earlier builds are excluded.
- Use matching client builds for this protocol. This is simulator and model evidence only. Native graphics, real hotbar and gauge behavior, network timing and sustained eight-client play still require field observation. No installation, publication or change to the frozen 1.0.0.0 release.

### 2026-12-19 JST — manual releases and room presentation, working tree only

- Paired Dragonsong runs lost all four P6 Akh Morn objects on the guest even with a fast model. The seven ground IDs were outside the encounter's discoverable `EObjId` class. Moving their declarations there preserved asset validation. Both 105-second P6 runs now check the boss cast and hits `27974, 27975, 27975, 27975` separately from helpers and verify creation, activation and removal of all four `2012803` objects. P3, P4.5 and P7 checks compare normal and delayed guests, including the protected ally, linked objects, movement and effects.
- A slow mesh used to block live combat state. Waiting for a cast target could restart a four-second bar after 1.25 or 4.25 seconds. Replay now accounts for both waits from the original receipt, discards finished bars and retains the latest visibility and motion for that spawn. Late movement uses an estimate along the original segment. Confirm the visual timing in a client. The delayed pet checks cover arrival, owner replacement, job mismatch and removal.
- Registered i735 training originally missed the effects of `7432`, `36920`, `3540` and `7560`. It now uses Eden's shared post-release component. The input regressions also reproduced early movement, a hit in the next damage window, lost queued Ley Lines after moving and an off-centre first press. Adjusted Ninja `18806` and Scholar `37037` now answer with their released IDs while retaining the base cooldown. See [manual ownership](DEVELOPMENT.md#job-definition-level-sync-and-encounter-ownership-2026-12-18-jst) and [room ownership](ROOM-LOCAL-OWNERSHIP.md#current-ownership).
- Local Release test build with packaging disabled, SHA-256 `A51201C7695900436D413B91505D18B395302E14DD939DEE2BED3920182B7C37` for `tataruhelper.dll`. The build had 0 errors and 17 warnings outside the changed files. One test host at a time with `NUnit.NumberOfTestWorkers=0`. `refactor-integrated.trx` passed 123/123 with no skips. This includes 21 jobs pressing successive actions on the Lv.90 dummy, registered Lv.100 dummy and Eden, plus the paired openings, delayed models, input identity, movement, ground, summon, mitigation and resurrection cases. Each setting samples two presses per job. Complete job kits still need separate evidence.
- The first supplemental run passed 23/24. The last simulated peer left its native adapters installed, so the next offline Eden fixture correctly refused to open. The test harness now restores the caller's services, native interfaces and bot flag at room exit. The isolation guard is unchanged. With the same plugin binary, `refactor-room-isolated.trx` passed 26/26 in the corrected harness, including the original test order, eight-seat ownership and lost-batch recovery, Divine Caress and the white mage bell, fairy and guest summon delivery, guest healing and placement, and host-only countdown after a wipe in P3 and the full combat duty.
- `refactor-presentation-and-legacy.trx` passed 32/32 after the harness correction. It repeats the 24 presentation cases and adds eight checks of unselected movement, resources and shield behavior at levels 70, 80, 90 and 100. Across the three passing runs, 157 distinct test IDs passed with zero skips. The test output and plugin output contained the same DLL hash.
- No client installation, live multiplayer observation or publication. The frozen 1.0.0.0 release is unchanged. [DEPRECATED] At that build, resource transfer between Dragonsong manual and delegated controllers and exact shared shield absorption remained open. The current design retains one local job model and a shared barrier ledger. A HUD percentage alone cannot establish a shield's numerical ledger.

### 2026-12-18 JST — selected combat and room playback refactor, working tree only

- [REMOVED] Separate Eden guest parties on controller changes, the partial Dragonsong guest rotation and action-ID guessing for delayed owner results. The registered dummy and duties use common job contracts and manual admission. The guest reports a release only after its original model accepts completion. The host applies an execution once. See [architecture](DEVELOPMENT.md#job-definition-level-sync-and-encounter-ownership-2026-12-18-jst) and [seat ownership](ROOM-LOCAL-OWNERSHIP.md).
- Baseline paired simulation found rejected Dragonsong P3 action 26416, P4.5 object 2012801 and tether 53, P7 actions 28052 and 28053, missing speech and split Eden fusion tracks on a slow model. A cast handed to the host could emit its release but fail its later native effect or HP application. The release authorization now follows the original actor, life, pull and damage window through impact. The host test compares the HP change with the single owner result and counts attempted second presses.
- Release test build, packaging disabled, plugin SHA-256 `FC17D2061A3DF8FF8C7494972755AF52E806B3CECC741C3883DC3D33CC271658`. Build completed with 0 errors and 17 warnings in files outside this change. One test host, `NUnit.NumberOfTestWorkers=0`. Two disjoint selections on the same binary passed 20/20. `handover-6.trx` passed 9/9 covering Dragonsong manual settlement and cast handover, P1/P3/P4.5/P7 opening windows, a stalled NPC and actor reuse, delayed Eden fusion and packet round trips. `release-focus.trx` passed 11/11 covering native response ownership, Dragonsong delegation, Eden model and medicine continuity, and three registered Lv.100 training checks. The latter cover Fire, gauge/recast selection, medicine, Ley Lines → Retrace → Between the Lines, and a registered Carbuncle → Solar Bahamut → independent hit → retirement.
- Earlier development runs are separate evidence. `input-2.trx` passed 85/85 including 21-job recasts in three configurations, invalid/duplicate requests and room cases. The final selection did not repeat that matrix or formal qualification. [DEPRECATED] Treating direct `Training100Scenario` tests as registered entry coverage.
- No deployment or live-client observation. Before release compare both clients on the reported Dragonsong P3/P4.5/P7 segments, including the protected ally, movement and Akh Morn's Edge presentations (actions 28052 and 28053), and verify native hotbar, pet and gauge behavior. Full cross-client Dragonsong resource transfer and exact shared shield accounting remain open. The pre-existing `UnknownHudOnlyShieldStillRefusesVitalWithoutChangingItsMaximum` expectation conflicts with observed baseline behavior. This change does not resolve that policy question.

### 2026-12-17 JST — SMN and interrupted casts, development only

- Builds/SMN-20261217, 0.8.69.0, MVID 83b7c8a3-94f5-40ae-a9ae-869f82ef9e96. Verified the outer console, embedded release.json, inner ZIP, nine payload hashes and tested plugin identity. SHA-256: plugin 6DC8E0C09EBE5307517A50D604D7DF9E42F145FCD0060E235B925E59FCC2FA2B; tests 7A2C8D3D07BD229AD3534105DE995461BB885A2CA809371E1C65D8457C45773A; EXE D9FC14C806081CA40EC0600C20BC392076ECFEF925AB316B46A5A94C8E6EB6F1; Windows ZIP D45EC685991114B78C8F11F5E57F6C5548EB86372B01348117C71BD78FB6C1E1.
- Release focus.trx, NUnit.NumberOfTestWorkers=0, 19 executed, 0 failed, 0 skipped. Filter: FullyQualifiedName~InnCarbuncleAllowsManualSolarBahamutOnDummyWithoutSecondSummon|FullyQualifiedName~InterruptedRuinCanRestartImmediately|FullyQualifiedName~GroundPresentationTests|FullyQualifiedName~RoomCopiesPersistentFieldsAndOwnedPawnAndRetiresBoth|FullyQualifiedName~ManualInput_100_SMN|FullyQualifiedName~ManualInput_90_SMN
- [DEPRECATED] Treating an enabled empty Carbuncle slot as the end of a primal. Use the source summon lockout. Dummy checks include independent primal damage, Solar → Bahamut → Solar → Phoenix, Rekindle below 75% and expiry at 75%, and immediate retry after cancelling Ruin III at 90/100. CN VFX 691 has RvSx/y/z 0.2; scale the visual by Action 25837 EffectRange (5), not the hit area. Live visuals, hotbar/gauge transitions and HoT server phase unverified. Prior 20:29:51 JST client log shows Bahamut creation followed by 25820, 7428 and 7449. Not a release freeze or installation.

### 2026-12-17 JST — native direct-hit display, development only

- Ordinary manual hits use one native action at application, not a marker followed by a separate HUD message. Already acknowledged skills (including synced Dragoon weaponskills) retain the split path. This is not a freeze or deployment. Font, colour, live animation delay and native input responsiveness are unverified.
- Builds/NativeHitText-20261217: Moniqi.Practice.dll SHA-256 0E99B7432771324D466174F1D3A76FD32FDBC438E9D78ED1BB803148FBE89DC9; AnoMech.Tests.dll SHA-256 7FDD276FACF5C300F359805C5F91AF05A11896DF40C4AEA46B9D688378526B47. Release, one test host, NUnit.NumberOfTestWorkers=0.
- direct.trx: 11 executed, 0 failed, 1 skipped (missing installed sheet path). Filter: FullyQualifiedName~ManualInput_100_MCH|FullyQualifiedName~ManualInput_100_BRD|FullyQualifiedName~ManualInput_100_WAR|FullyQualifiedName~ManualInput_90_BLM|FullyQualifiedName~ManualGroup_100_PLD|FullyQualifiedName~ManualInput_100_DRG|FullyQualifiedName~DragoonConfirmsComboOnceBeforeTheActualHit|FullyQualifiedName~ManualGuestNinjaUsesAdjustedMudrasAndResolvesSuitonOnce|FullyQualifiedName~ManualInput_100_SMN|FullyQualifiedName~ManualInput_100_BLM|FullyQualifiedName~ManualInput_90_DRG|FullyQualifiedName~ManualInput_90_BRD
- combo.trx: same binaries with installed CN sheets, 1 executed, 0 failed, 0 skipped. Filter: FullyQualifiedName~DragoonConfirmsComboOnceBeforeTheActualHit. Combined: 12 distinct passed.

#### Tataru display name (2026-12-17 JST, 0.8.69.0 tataru/r1)

Frozen `Builds/FieldReview-20261217/tataru/r1/`, build `51cb6f8c-efb9-47a3-b68b-0ec19b324112`. Not deployed. [DEPRECATED] `Moniqi 副本练习室` as the display name. Both plugin archives, repository index and file product title use `塔塔露帮手`; package ID `Moniqi.Practice` and `/moniqi` are unchanged. All 2,169 frozen source copies and 405 frozen artifacts matched; only `Native/Runtime/AGENTS.md` differed in the working tree at closeout. The two 1080p videos under `Builds/塔塔露帮手视频/` use isolated console views with example data, not client recordings. Live plugin listing and in-game display remain unverified.

Serial Release VSTest, `NUnit.NumberOfTestWorkers=0`. Executed / failed / skipped: unfiltered ControlBridgeTests 127 / 0 / 0; frozen `test-encounter-core.ps1` 830 / 0 / 0; unfiltered `verify-practice-update-check.ps1` 39 / 0 / 0 assertions. Exact core `--TestCaseFilter` (`core/filter.txt`):

<details><summary>Core selection</summary>

```text
FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~CombatManualFollowupTests|FullyQualifiedName~ManualRecastTests|FullyQualifiedName~IndependentArenaRunsTheSelectedBardThroughItsSongCycle|FullyQualifiedName~SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach|FullyQualifiedName~NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition|FullyQualifiedName~PartyCastObservesDisplacementWithoutNavigation|FullyQualifiedName~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling|FullyQualifiedName~EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines|FullyQualifiedName~CombatDsrLeyLinesTests|FullyQualifiedName~BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd|FullyQualifiedName~BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter|FullyQualifiedName~BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease|FullyQualifiedName~BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs|FullyQualifiedName~BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand|FullyQualifiedName~TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline|FullyQualifiedName~ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff|FullyQualifiedName~BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont|FullyQualifiedName~ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast|FullyQualifiedName~SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel|FullyQualifiedName~BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty|FullyQualifiedName~SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge|FullyQualifiedName~SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand|FullyQualifiedName~BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks|FullyQualifiedName~DancerCanSpendOnlyOneDawnPerTechnicalFinish|FullyQualifiedName~DancerTwoTargetFillerRespectsTheActiveCombo|FullyQualifiedName~DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton|FullyQualifiedName~OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets|FullyQualifiedName~MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry|FullyQualifiedName~ContinuousP5KeepsTheGaugeEarnedInRescue|FullyQualifiedName~LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan|FullyQualifiedName~EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|FullyQualifiedName~EquippedDefenseReachesItsRecipientAndExpires|FullyQualifiedName~EquippedAlternateUsesItsOwnRepeatedAttacks|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak|FullyQualifiedName~PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora|FullyQualifiedName~ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady|FullyQualifiedName~CombatPositionalTests|FullyQualifiedName~PositionalPotencyRequiresTheRealComboForItsComboTier|FullyQualifiedName~FangAndClawGetsItsFlankPotencyWithoutAPose|FullyQualifiedName~Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth|FullyQualifiedName~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|FullyQualifiedName~SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence|FullyQualifiedName~CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts|FullyQualifiedName~CnConditionalReaperKeepsEnhancementSeparateFromBase|FullyQualifiedName~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|FullyQualifiedName~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|FullyQualifiedName~CombatAttributeTimelineTests|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~ConfirmedEnemyDamageTests|FullyQualifiedName~NpcHealingClosedLoopTests|FullyQualifiedName~OwnedShieldIncomingIntegrationTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~NativePercentBarrierTests|FullyQualifiedName~DragonsongAudioMotionTests|FullyQualifiedName~DragonsongPhaseEndingTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~BgmPlaybackReadbackTests|FullyQualifiedName~OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots|FullyQualifiedName~AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext|FullyQualifiedName~JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot|FullyQualifiedName~FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses|FullyQualifiedName~RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|FullyQualifiedName~EquippedDragoonUsesOneClockAndDropsRetiredTargets|FullyQualifiedName~DueSwingStillHitsOnceThenUsesTheFullWeaponDelay|FullyQualifiedName~ManualSwingsStartStopAndResumeWithOrWithoutAnOpeningButton|FullyQualifiedName~EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss|FullyQualifiedName~SummonerPhysickIsScopedToOwnedNumericSessions|FullyQualifiedName~SummonerPhysickHealsOnlyTheSelectedAlly|FullyQualifiedName~GuestPhysickReleasesOnceOnTheSelectedHost|FullyQualifiedName~CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime|FullyQualifiedName~EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss|FullyQualifiedName~AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments|FullyQualifiedName~SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps|FullyQualifiedName~EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton|FullyQualifiedName~EquippedDancerCompletesPresentedStepsAndHitsBothOriginals|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle|FullyQualifiedName~SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah|FullyQualifiedName~BothCrystallizeWingsConsumeBarriersAndHealthAtImpact|FullyQualifiedName~HallowedWingsHitsOnlyItsHalfAfterTheTankDrag|FullyQualifiedName~SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn|FullyQualifiedName~BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~ManualDragoonSurvivesCrystalRays|FullyQualifiedName~EdenBoundaryChecksDancersClientContact|FullyQualifiedName~AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps|FullyQualifiedName~BlastburnEndsTheApproachWhenItDisplacesThePlayer|FullyQualifiedName~AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet
```

</details>

| Artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` | `22BB72FDF51F728EDC9EB2DCC02DAD75FD739BDE3E5BB7A0A2CB7602143853D3` |
| `frozen-binaries.json` | `9FD73C164046D36E7907FC161A369709F8EE12A167DEF8C61454664265595982` |
| `runtime/Moniqi.Practice.dll` | `9EC6AAC8CA991E664CEB34A819515B75E221EF1DDD1BC32DBAC5075D1509FB4C` |
| `runtime/AnoMech.Tests.dll` | `402FDBE8E0831A9417090F021648E416F0AA9A0CBF65270B7D33B5553809A49B` |
| `runtime/AnoMech.Relay.dll` | `537BF3DD505822BCD434EE318D7C1A0E95EA96FCAE0FFD66F211D3D5C873618D` |
| `bridge/ControlBridgeTests.dll` | `96F1C99489B771E4C379DD575E97A5D2195038305FEE623D5E84A41CB71C14B7` |
| `src/Tools/encounter-validation/test-encounter-core.ps1` | `199C24973ADA81A0182AADCCCD2F853ADF4DD0123A961F09AEEE2C867DC73505` |
| `src/Tools/verify-practice-update-check.ps1` | `9A57F8D47F1CA12EC2A7ED294BBEA8714C5D83471A15064F84A16E1963152643` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `50D27E6D669565EE64456040ED13BF4A3B8DBD389D4ACB0669E4146944783DB5` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `64A90566A4132B9BB6D70E0B9CC7E2983E8EC5CBC45D9CF9180D4D5BD649B886` |
| `dist/Moniqi-Practice-Windows.zip` | `6C8284074884623EF3740E0A00889F6AC7AD310E482FEE74294AEB36160AAD20` |
| `selected.json` | `2EE8C941AA9574A66C33DD6746C3ED91664AB573AE0471737DF5264E29D28AE7` |
| `bridge-tests/test.trx` | `F67D59A0194639720D8157E212A327F2C6CC6032C0891C42578F7036905A40F5` |
| `core/filter.txt` | `54AED861B34C462611E9C1B2434282F80471C7160AC5DCBD210E4054DA944F3A` |
| `core/encounter-core.trx` | `C6EFA7DCFF6DCBF7D4816FFBB04A743849F9A2897FCB9A95DCB40089B95BAAFD` |
| `core/regression.json` | `C1F6DC59B28DBFE91A7CB2A67E9FA7D85CF8AB1447790AE8DFE4E2B8FB416525` |
| `check-update/results.json` | `38C8C7215CE05421F60A263CFD4357602FC82EBB13F1695F35DA0A5371738895` |

#### Installed movement curves (2026-12-17 JST, 0.8.69.0 r2)

Frozen `Builds/FieldReview-20261217/feedback/r2/`, build `dfabed82-ece6-4b7a-8f9a-ca5f53ca0156`. Rechecked 2,168 frozen source copies against the manifest and 405 frozen files. Not deployed. Workspace drift at closeout (11 inputs): Native/Runtime/AnoMech/Cn/CnBuildBinding.cs, Native/Runtime/AnoMech/Cn/CnClientRelease.cs, Native/Runtime/AnoMech/Plugin.cs, Native/Runtime/AnoMech/Windows/ClientBridgeWindow.cs, Native/Shared/ControlProtocol/ControlClient.cs, Native/Shared/ControlProtocol/GameConnectionDiagnostics.cs, Tools/AnoMechReuse/integration/Moniqi.Practice.json, Tools/AnoMechReuse/integration/SinglePath.targets, Tools/PracticeConsole/ConsoleWindow.xaml.cs, Tools/PracticeConsole/PracticeUpdates.cs, Tools/PracticeConsole/首次使用.txt. These results only cover r2. Includes the r1 caster fields, registered pet and damage presentation changes. [DEPRECATED] Uniform skill travel as the primary path. Installed CN integration used the native data provider and trajectory, checked all 28 supported windows and sampled 240 positions per action, with selected distance keys, Egress dual tracks and malformed file checks. This does not verify retail interpolation, 30 Hz, live positions, action timing, HUD appearance, hotbar or multiplayer in-client behavior.

Serial Release VSTest `NUnit.NumberOfTestWorkers=0`, executed / failed / skipped: `FullyQualifiedName~SkillMovementTimelineTests` 1 / 0 / 0; unfiltered ControlBridgeTests 127 / 0 / 0; targeted 345 / 0 / 0; frozen `test-encounter-core.ps1` 830 / 0 / 0. Selections overlap.

| Artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` | `E0AA8B4A646E1DEFBCD16C8070AE6CDCCAFAF8FDE9983A291E8D49449E55A587` |
| `runtime/Moniqi.Practice.dll` | `A73D03A212A950CBDBFDAB00A988B5BE8637DA80BBA2215D501003951FF32FE7` |
| `runtime/AnoMech.Tests.dll` | `E3D71551EBA511909C284739BEC46F8278859E39BF9A92C52AF943CAB2187EC2` |
| `runtime/AnoMech.Relay.dll` | `9B3321F67BDC4242FF7DCC84335ACF147DD2A88D8E0259F698C12A8C87AA64F2` |
| `bridge/ControlBridgeTests.dll` | `289D914DB187FD71107C627BCCBD9F8FFDA42E9B481D2B8B39BA8B1E879BF061` |
| `src/Tools/encounter-validation/test-encounter-core.ps1` | `199C24973ADA81A0182AADCCCD2F853ADF4DD0123A961F09AEEE2C867DC73505` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `A2D633E1EB6FF9E26A57F7EC293B0013306FDFF1A70E14A696AE5612F1D8CEBA` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `5775E1A52EB2DCCE366B3204E1F017AAE28784DD832BF252FD241B9ACC8A6E2A` |
| `dist/Moniqi-Practice-Windows.zip` | `0C5AB23F2935F820FD8566ABFC126AE23E379709D75F540B8898E5043E266041` |
| `frozen-binaries.json` | `35FA2987F202EEDB066F8528D17004251272D2F9D84C5E7E387AC297F3EBC39B` |
| `selected.json` | `C235822E982B030AD38D041F27F3492CB3FAA120D876B5B46F892294DCB909BA` |
| `curves/test.trx` | `BF896020CA67B5B74138B496EEAD511C6403CF5AB126990FE77DE1DCCA4E3565` |
| `bridge-tests/test.trx` | `569643A7D63E21E559B1040EDDEEC595D7747125BF77620D15E3DD5B1839E713` |
| `targeted/test.trx` | `B50E317DA520B6624ECD8FB0148423D85148111EA271592F5C4FEDDB106C97A7` |
| `core/encounter-core.trx` | `49C31D0787DAAC45E28977B9727A31F298E225758A577963E4BA9383DD238BB4` |
| `core/regression.json` | `C528BCAE24729382CCBB733947688BB0F2F95F12061DAFE3435A599A1BB02BD3` |
| `targeted/filter.txt` | `DF104CAD76146E96BEFEDA107F886FCC26C023CA0D70DA14F023E4A629BF1B06` |
| `core/filter.txt` | `54AED861B34C462611E9C1B2434282F80471C7160AC5DCBD210E4054DA944F3A` |

<details><summary>Exact targeted and core filters (in order)</summary>

```text
FullyQualifiedName~SkillMovementTimelineTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~DamageFlyTextTests|FullyQualifiedName~CombatPersistentPetTests|FullyQualifiedName~CombatMnk100SkillsTests|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~CombatTimedSummonBridgeTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~DragonsongLeyLinesFactoryTests|FullyQualifiedName~CombatPlayerGroundProbeTests
FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~CombatManualFollowupTests|FullyQualifiedName~ManualRecastTests|FullyQualifiedName~IndependentArenaRunsTheSelectedBardThroughItsSongCycle|FullyQualifiedName~SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach|FullyQualifiedName~NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition|FullyQualifiedName~PartyCastObservesDisplacementWithoutNavigation|FullyQualifiedName~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling|FullyQualifiedName~EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines|FullyQualifiedName~CombatDsrLeyLinesTests|FullyQualifiedName~BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd|FullyQualifiedName~BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter|FullyQualifiedName~BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease|FullyQualifiedName~BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs|FullyQualifiedName~BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand|FullyQualifiedName~TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline|FullyQualifiedName~ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff|FullyQualifiedName~BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont|FullyQualifiedName~ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast|FullyQualifiedName~SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel|FullyQualifiedName~BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty|FullyQualifiedName~SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge|FullyQualifiedName~SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand|FullyQualifiedName~BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks|FullyQualifiedName~DancerCanSpendOnlyOneDawnPerTechnicalFinish|FullyQualifiedName~DancerTwoTargetFillerRespectsTheActiveCombo|FullyQualifiedName~DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton|FullyQualifiedName~OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets|FullyQualifiedName~MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry|FullyQualifiedName~ContinuousP5KeepsTheGaugeEarnedInRescue|FullyQualifiedName~LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan|FullyQualifiedName~EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|FullyQualifiedName~EquippedDefenseReachesItsRecipientAndExpires|FullyQualifiedName~EquippedAlternateUsesItsOwnRepeatedAttacks|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak|FullyQualifiedName~PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora|FullyQualifiedName~ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady|FullyQualifiedName~CombatPositionalTests|FullyQualifiedName~PositionalPotencyRequiresTheRealComboForItsComboTier|FullyQualifiedName~FangAndClawGetsItsFlankPotencyWithoutAPose|FullyQualifiedName~Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth|FullyQualifiedName~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|FullyQualifiedName~SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence|FullyQualifiedName~CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts|FullyQualifiedName~CnConditionalReaperKeepsEnhancementSeparateFromBase|FullyQualifiedName~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|FullyQualifiedName~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|FullyQualifiedName~CombatAttributeTimelineTests|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~ConfirmedEnemyDamageTests|FullyQualifiedName~NpcHealingClosedLoopTests|FullyQualifiedName~OwnedShieldIncomingIntegrationTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~NativePercentBarrierTests|FullyQualifiedName~DragonsongAudioMotionTests|FullyQualifiedName~DragonsongPhaseEndingTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~BgmPlaybackReadbackTests|FullyQualifiedName~OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots|FullyQualifiedName~AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext|FullyQualifiedName~JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot|FullyQualifiedName~FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses|FullyQualifiedName~RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|FullyQualifiedName~EquippedDragoonUsesOneClockAndDropsRetiredTargets|FullyQualifiedName~DueSwingStillHitsOnceThenUsesTheFullWeaponDelay|FullyQualifiedName~ManualSwingsStartStopAndResumeWithOrWithoutAnOpeningButton|FullyQualifiedName~EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss|FullyQualifiedName~SummonerPhysickIsScopedToOwnedNumericSessions|FullyQualifiedName~SummonerPhysickHealsOnlyTheSelectedAlly|FullyQualifiedName~GuestPhysickReleasesOnceOnTheSelectedHost|FullyQualifiedName~CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime|FullyQualifiedName~EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss|FullyQualifiedName~AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments|FullyQualifiedName~SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps|FullyQualifiedName~EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton|FullyQualifiedName~EquippedDancerCompletesPresentedStepsAndHitsBothOriginals|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle|FullyQualifiedName~SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah|FullyQualifiedName~BothCrystallizeWingsConsumeBarriersAndHealthAtImpact|FullyQualifiedName~HallowedWingsHitsOnlyItsHalfAfterTheTankDrag|FullyQualifiedName~SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn|FullyQualifiedName~BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~ManualDragoonSurvivesCrystalRays|FullyQualifiedName~EdenBoundaryChecksDancersClientContact|FullyQualifiedName~AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps|FullyQualifiedName~BlastburnEndsTheApproachWhenItDisplacesThePlayer|FullyQualifiedName~AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet
```

</details>

#### Manual feedback candidate (2026-12-17 JST, 0.8.69.0 r1)

Frozen `Builds/FieldReview-20261217/feedback/r1/`, build `e9d76012-33be-49b9-bfd5-7b2a21927bdf`. Rechecked all 2,165 source inputs, copies and 405 frozen files after testing. Not deployed. The prior 0.8.68.0 r4 client log at 13:46 shows pre-entry Carbuncle, Solar player actions without a demi spawn or helper hit on a dummy; 13:47 shows the Eden spawn. Five 3573 declines at 14:12–14:22 required a location request. [REMOVED] Hardcoded white named damage and instant skill placement. See DEVELOPMENT.md §4.1. The installed CN `LogMessage` rows distinguish named skill hits. All 28 travel windows match C117/C177 start and length from the installed Action.AnimationEnd timelines (`../tmb.log`). Linear interpolation, 30 Hz playback, actual HUD style, native hotbar routing and live multiplayer need client verification. The dummy fixture simulates a registered Buddy and checks a distinct Solar emitter and damage without an in-run Carbuncle spell. Not exhaustive action coverage.

Serial Release VSTest, `NUnit.NumberOfTestWorkers=0`. Executed / failed / skipped: targeted 344 / 0 / 0; unfiltered ControlBridgeTests 127 / 0 / 0; frozen `test-encounter-core.ps1` 830 / 0 / 0. Selections overlap.

| Artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` | `B59B633B7711066C29741853F16C027E6B7B61E6D276D65B94844A1F0E4BD9DE` |
| `runtime/Moniqi.Practice.dll` | `9D74AFD513D04E4AAB891EA51568DD9C1944FEFF17E380D6DCA7D8C008943E72` |
| `runtime/AnoMech.Tests.dll` | `AA8FB981A997C6BA2E7E127D15528BE7BC92C1DFA24F615065E0664D0DA082C2` |
| `runtime/AnoMech.Relay.dll` | `E90CA70688D3FFC8B15D544FB4F408CDFD884FF6ED5E69DFCA58F945E20334E9` |
| `bridge/ControlBridgeTests.dll` | `FD9F4BF5698EFDAF07AF7485A73CB2B9EE1FD022705A5681A35FE16CD2954F19` |
| `src/Tools/encounter-validation/test-encounter-core.ps1` | `199C24973ADA81A0182AADCCCD2F853ADF4DD0123A961F09AEEE2C867DC73505` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `72A0D3E09251AC705D9C190F351EC7701A8845E065E645C8B7D953792A944868` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `A03404D4691F312FC80AF3B2637D86BC1A42C9EF964B5E347B3358C1E6DB4ECC` |
| `dist/Moniqi-Practice-Windows.zip` | `06D1A0E1536CE758F0EDA2F7ADE90A19DFBDFC88A6B3BA34ACA407C87D812801` |
| `frozen-binaries.json` | `2E273CB51A3B77D347777E5E602F59A1B3D283EB167C562BEEACAF4068D2786A` |
| `targeted/test.trx` | `59C546781A9DDDEBF40B9BAA37A65214F4A177FDA048EABF3F74293EA0F4C085` |
| `bridge-tests/test.trx` | `DBF1D5A1125DB75DD621312C508574C50682330EF899887D4E076AFF4E59E20E` |
| `core/encounter-core.trx` | `80949CCDEA0D27072F2CAB68B4041C2DEA6F7439C59C193DF57282C45994356C` |
| `core/regression.json` | `372D8D9822BA9CF571009A7B90A923DFDEF763AA807FBC626DAC6A3CBA1D3D1E` |
| `targeted/filter.txt` | `27FB3ED228D3FD9745BF957C92DBE337D88B705F9457D487D068F757F2FF0803` |
| `core/filter.txt` | `54AED861B34C462611E9C1B2434282F80471C7160AC5DCBD210E4054DA944F3A` |

<details><summary>Exact targeted and core filters (in order)</summary>

```text
FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~DamageFlyTextTests|FullyQualifiedName~CombatPersistentPetTests|FullyQualifiedName~CombatMnk100SkillsTests|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~CombatTimedSummonBridgeTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~DragonsongLeyLinesFactoryTests|FullyQualifiedName~CombatPlayerGroundProbeTests
FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~CombatManualFollowupTests|FullyQualifiedName~ManualRecastTests|FullyQualifiedName~IndependentArenaRunsTheSelectedBardThroughItsSongCycle|FullyQualifiedName~SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach|FullyQualifiedName~NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition|FullyQualifiedName~PartyCastObservesDisplacementWithoutNavigation|FullyQualifiedName~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling|FullyQualifiedName~EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines|FullyQualifiedName~CombatDsrLeyLinesTests|FullyQualifiedName~BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd|FullyQualifiedName~BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter|FullyQualifiedName~BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease|FullyQualifiedName~BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs|FullyQualifiedName~BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand|FullyQualifiedName~TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline|FullyQualifiedName~ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff|FullyQualifiedName~BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont|FullyQualifiedName~ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast|FullyQualifiedName~SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel|FullyQualifiedName~BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty|FullyQualifiedName~SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge|FullyQualifiedName~SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand|FullyQualifiedName~BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks|FullyQualifiedName~DancerCanSpendOnlyOneDawnPerTechnicalFinish|FullyQualifiedName~DancerTwoTargetFillerRespectsTheActiveCombo|FullyQualifiedName~DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton|FullyQualifiedName~OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets|FullyQualifiedName~MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry|FullyQualifiedName~ContinuousP5KeepsTheGaugeEarnedInRescue|FullyQualifiedName~LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan|FullyQualifiedName~EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|FullyQualifiedName~EquippedDefenseReachesItsRecipientAndExpires|FullyQualifiedName~EquippedAlternateUsesItsOwnRepeatedAttacks|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak|FullyQualifiedName~PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora|FullyQualifiedName~ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady|FullyQualifiedName~CombatPositionalTests|FullyQualifiedName~PositionalPotencyRequiresTheRealComboForItsComboTier|FullyQualifiedName~FangAndClawGetsItsFlankPotencyWithoutAPose|FullyQualifiedName~Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth|FullyQualifiedName~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|FullyQualifiedName~SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence|FullyQualifiedName~CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts|FullyQualifiedName~CnConditionalReaperKeepsEnhancementSeparateFromBase|FullyQualifiedName~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|FullyQualifiedName~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|FullyQualifiedName~CombatAttributeTimelineTests|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~ConfirmedEnemyDamageTests|FullyQualifiedName~NpcHealingClosedLoopTests|FullyQualifiedName~OwnedShieldIncomingIntegrationTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~NativePercentBarrierTests|FullyQualifiedName~DragonsongAudioMotionTests|FullyQualifiedName~DragonsongPhaseEndingTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~BgmPlaybackReadbackTests|FullyQualifiedName~OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots|FullyQualifiedName~AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext|FullyQualifiedName~JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot|FullyQualifiedName~FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses|FullyQualifiedName~RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|FullyQualifiedName~EquippedDragoonUsesOneClockAndDropsRetiredTargets|FullyQualifiedName~DueSwingStillHitsOnceThenUsesTheFullWeaponDelay|FullyQualifiedName~ManualSwingsStartStopAndResumeWithOrWithoutAnOpeningButton|FullyQualifiedName~EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss|FullyQualifiedName~SummonerPhysickIsScopedToOwnedNumericSessions|FullyQualifiedName~SummonerPhysickHealsOnlyTheSelectedAlly|FullyQualifiedName~GuestPhysickReleasesOnceOnTheSelectedHost|FullyQualifiedName~CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime|FullyQualifiedName~EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss|FullyQualifiedName~AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments|FullyQualifiedName~SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps|FullyQualifiedName~EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton|FullyQualifiedName~EquippedDancerCompletesPresentedStepsAndHitsBothOriginals|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle|FullyQualifiedName~SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah|FullyQualifiedName~BothCrystallizeWingsConsumeBarriersAndHealthAtImpact|FullyQualifiedName~HallowedWingsHitsOnlyItsHalfAfterTheTankDrag|FullyQualifiedName~SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn|FullyQualifiedName~BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~ManualDragoonSurvivesCrystalRays|FullyQualifiedName~EdenBoundaryChecksDancersClientContact|FullyQualifiedName~AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps|FullyQualifiedName~BlastburnEndsTheApproachWhenItDisplacesThePlayer|FullyQualifiedName~AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet
```

</details>


#### Job ownership and level sync (2026-12-17 JST, working copy)

**Scope.** [REMOVED] The i735 player model no longer selects gear through a recorded Eden seat. `CombatJobCatalog` identifies the job. `CombatSyncedJob` applies the effective preset or equipment snapshot and creates the existing `CombatJobModelBridge`. `CombatJobSync` selects transport behavior. The public encounter contract `ICombatEncounter100` creates `CombatParty100` by default. Eden adds its scenario hooks through `FruPartyCombat`. Training uses the default session and still reuses zone presentation assets. The i605 and i735 runners keep separate scheduling. See `DEVELOPMENT.md` §4.1 for the source map.

**Behavior.** The i735 random stream retains its original seed key. Dragonsong provides healing expiry ownership through `IDutyNumbers`. Selected job models stop periodic damage after explicit removal of the matching hostile grant. Drakesbane recognizes either fourth combo step for the release marker. Its training check uses the close dummy with no raid AI, verifies both chains and checks that dispelled damage stops.

**Developer evidence.** An earlier exploratory run was stopped after a Monk recovery failure. An intermediate build passed 104 of 105 checks and exposed a Dragoon test that assumed AI targeting. Those runs do not cover the revised files. The separate Release build under `Builds/FieldReview-20261217/shared-jobs/review/` produced 15 warnings and zero errors. The following single-worker VSTest selection ran 105 checks with 105 passed, zero failed and zero skipped, including one manual training case per job at each level. The installed CN action sheet was used with a simulated client. This is a focused development check only. Full skill coverage, rendered feedback, network load and ordinary pulls remain unverified here. No candidate freeze, release gates, live reload or deployment took place.

```text
Name=ManualRole_100_MNK|FullyQualifiedName~CombatSyncedJobTests|FullyQualifiedName~DragoonComboUsesOneLevel100ModelWithoutRaidAI|FullyQualifiedName~ManualActionRoutingTests|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~SourceRecastMirrorRecoveryTests|Name~ManualTraining100_|Name~ManualTraining90_
```

| Artifact | SHA-256 |
| --- | --- |
| `Moniqi.Practice.dll` | `BD2BB913BCD7701C0DDD18294B4F160E2A923789EC193AFB7DD0E8A1C4512CCA` |
| `AnoMech.Tests.dll` | `C70CB0C857080ABE9BFF9C615F2C3FB43F043F36FA484956E7534575A614CEA4` |
| `Moniqi.JobEngine.dll` | `1446EBE7AC04EEAD57AFEBC399F80914DFB24CFC3D2080623AD2FC77F6D45828` |
| `equipment-100-i735-v1.json` | `8CF472554E54581E6195F0CE7D660CB5D686FB2AC64491C6FA254075F42D4E1A` |
| `review.trx` | `F7173CD5A8AE4CB4360EAB7D6AA5FCC711883A324F7EE0283A0C2EA674DD11EC` |

#### Manual combat verification (2026-12-17 JST, 0.8.68.0 r4)

[DEPRECATED] r3 core ran 817 cases, 0 failed, 0 skipped, **coverage gate failed**: `EquippedKitWeaponUsesOneClockAndDebitsOnlyItsCurrentOriginal` no longer exists after the kit-specific swing handler was removed. No r3 qualification. The only source change for r4 is the core selector: require current clock ownership, stale target rejection, actual swing timing, live-seat swing start/stop/resume and the new Physick checks. All 100 requested names exist in source; require actual matching TRX groups before acceptance.

Build `1277efa3-8708-476d-bd02-e849e0b2e5c8`, `Builds/FieldReview-20261217/manual0868-local/r4/`, revision `639330779635796129`. Graph 84/84, 14 engine scripts exited zero. Unfiltered ControlBridgeTests: 127 executed, 0 failed, 0 skipped. Core started at 13:20 JST and was stopped at user request before completion. No final core counts. Targeted and extra did not run. Not release-qualified. Exact attempted core selector: `r4/core/filter.txt` (hash below).

**Local install only, 2026-12-17 JST.** Matched 2,165 source files and 405 frozen files. Compared the prior console package to its installed release rather than the distinct legacy update package. Backed up the old files under `before-install/`. Verified all 11 installed plugin directories and 20 distribution files. Reloaded in the inn: the manager retained the startup label 0.8.57.0 but runtime `c98c7fa3-4f04-40f6-9234-51237c2a512e` reported the exact r4 build and 0.8.68.0. Restarted the console and confirmed v0.8.68 connected and inn-ready. No live combat verification or external publication.

| Evidence path under manual0868-local | SHA-256 |
|---|---|
| `r3/core/encounter-core.trx` | `6974E09AD31E144886C502AC73AD21C547E0E3C41E36E13EA9F1469CE496CC66` |
| `r3/core/regression.json` | `8ACA680EBA9DECA5EB5B77C1401A7F37D6454783BA7A2D4136A51044822981E5` |
| `r4/source-manifest.json` | `5DB99E289E4ED73D6FAEC3C9E783522814F77A96E93724E3C6326BEEC244F6FF` |
| `r4/frozen-binaries.json` | `0F807D62527EFCB5316EA565CFDCC3E07B2CFB332FE7A46F92D65F8AFB981713` |
| `r4/runtime/Moniqi.Practice.dll` | `47AFA33FA11F30DF4DCCD811FDEFFA57CAF8CC31A7CB4F2D59B48E67BB9502F8` |
| `r4/runtime/AnoMech.Tests.dll` | `1C6E5E75694A68E5A18F534563C8372B8F6EA0CC56019EA01C94712AEE82CAE1` |
| `r4/bridge/ControlBridgeTests.dll` | `5DF94F5ACAE37984B4C930429EF12BF99760AD3FE9A8D8907779DED78037CAA0` |
| `r4/bridge-tests/test.trx` | `71C77FD315EBB9AC31E7CD3FC510892F8E1F6C4B65A2D876D9B373CCD6C27A94` |
| `r4/dist/PracticeConsole/MoniqiConsole.exe` | `6D44AF7C96E9EDEFA2CCFC1F065A62A5182D1149FC1F0B96C69CD7D3FE03673D` |
| `r4/engine/cases.json` | `E17472098664651CC1AD9230399F9E8E7DE7D8B8768CF2FCF3293566859A3B6F` |
| `r4/core/filter.txt` | `54AED861B34C462611E9C1B2434282F80471C7160AC5DCBD210E4054DA944F3A` |
| `r4/dist/PracticeConsole/Moniqi.Practice.zip` | `312FA8B30135FFE3CE5CA83D112976EEEAA0EB096F9A00F371D4375DAA9E64BD` |
| `r4/installed.txt` | `90C512151641A574AFA6AB3980D837DB9E89A16EEA48071166C0FF32614FC28C` |
| `r4/distribution.txt` | `679A32CE76148C7AF37A55DC01E5966855D6F521CFCBBFA358DFE76FD9112B78` |
| `r4/loaded.json` | `472E6FC20E87B94C40129B913E45995C8A833AE4AF40D2E8DE206CCEA41BB035` |
| `r4/connected.json` | `82A8D2CE99B5B6842EE094995A26B062DDD6276FF2CCA3C46C5AA94D2C93495B` |

#### Shared manual input and Summoner Physick (2026-12-17 JST, 0.8.68.0 r3)

**Development only, not deployed.** Frozen build `d8ad8e9b-7aaa-4e92-8aa1-6ae0fcd932dc`, 2,165 files in `Builds/FieldReview-20261217/manual0868-local/r3/`. The selected 90/100 numeric session admits Summoner Physick (16230), distinct from Scholar 190. The pinned source provides an identity but not a spell. The local build adds the missing cast using the shared healing pipeline: 400 potency, 400 MP, 1.5 s base cast, 2.5 s base recast. Application delay uses the matching Scholar timeline (1.03 s, not field timed); no independent SMN Mind/stat calibration is claimed. [REMOVED] The opening sweep no longer excludes five IDs by number. It tests available model actions, not missing definitions. Hide, Peloton, Repose and Sleep are still absent from that model. Do not treat catalog coverage as full hotbar acceptance.

**Session and room checks.** Standalone 70/80/90/100 sessions reject 16230. Both owned levels heal an injured selected ally. Both guest seat types at both levels replay one release on the selected host with the original input sequence despite a duplicate completion. These simulated rooms do not prove actual two-client playback or native rendering. No AI rotation changes. Corrected test inputs for the Eden level and Starry Muse ground position, separated unsynced numeric packets from selected-duty presentation and tested priority queries under matching GCD, song and movement rules. P1 Lance Charge now has a reachable melee positive control and a ranged-only negative control in the test; the duty already excludes Piercing Talon.

**Prior runs.** [DEPRECATED] `r1` failed 3/817 core and 35/1,177 extra (overlapping tests), zero skipped. `r2` packaging stopped before tests because the file list omitted a Chinese filename. `r3` uses UTF-8 and the same path set as `r1`. The following incremental runs under `Builds/FieldReview-20261217/manual-parity/` are diagnostic only, not frozen evidence. The one `resume1` failure was the Bard baseline without a phase window.

| Run | Executed | Failed | Skipped | TRX SHA-256 | Filter |
|---|---:|---:|---:|---|---|
| resume1 | 136 | 1 | 0 | `DCC8BFA45910A92C4D964EB2E373567AD8572E0DBCB96747677909C5E325A28E` | `FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal\|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequence\|FullyQualifiedName~SamuraiUsesCurrentFuka\|FullyQualifiedName~AllJobsSettleOneDiscreteHit\|FullyQualifiedName~DeniedDamageDoesNotRoll\|FullyQualifiedName~FailedConfirmationRetains\|FullyQualifiedName~SelectedGenericBatchKeeps\|FullyQualifiedName~P1ReadyOriginalOffensiveGcd\|FullyQualifiedName~P1SelectionPreservesOriginalMelee\|FullyQualifiedName~DragonsongRequiredTravelHolds\|FullyQualifiedName~P1RecoveryMinuteLance` |
| resume2 | 21 | 0 | 0 | `B38A8B90E00DB9DAE4FD12D89598D3C7CC1D7B6DBFF71D28CE496301894634BD` | `FullyQualifiedName~SummonerPhysick\|FullyQualifiedName~SelectedGenericBatchKeeps` |
| resume3 | 7 | 0 | 0 | `5C00438FA09BE6E308356469B87085CD841C375B815E918EE32365AD8C17D07F` | `FullyQualifiedName~GuestPhysick\|FullyQualifiedName~SummonerPhysick` |

**Input provenance.** Upstream HEAD is `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, not a clean checkout. The existing six-line Mantra change in `src/Game/Potency.ts` has SHA-256 `E1D66A5CD23726F3CA8C87B4C983C3EA52C2A924516BB1978C2C57B69E24961E` in both r1 and r3 engine manifests. No upstream edits made in this pass. All 170 r3 generator input hashes matched local inputs. Separate `../role-preview/preview-results.json` records 48 prototype engine checks for Hide, Peloton, Repose and Sleep; no runtime or client integration is implied. Do not deploy the prototype.

**Frozen checks at 12:50 JST.** Unfiltered `ControlBridgeTests.dll`: 127 executed, 0 failed, 0 skipped. Action/replacement graph: 84 passed, 0 failed. Fourteen additional scripts exited 0 (see `engine/cases.json`). Core started; targeted, extra, final drift and scope checks are not certified here. See `../r3-state.log` and each suite's TRX and `filter.txt` before continuing. The runner produces `record.md` only after all suites and checks; review before merging.

| File under r3 | SHA-256 |
|---|---|
| `source-manifest.json` | `3AF39A06966FF5649DEBD96A2E0EBF86A5BB8CB5AEA51C0032C93F130A8CD902` |
| `frozen-binaries.json` | `C28AC0A742BEE90640FC7FAECE1BA9FBDF74ED32D890E8FF6AB8ED290923DE8B` |
| `runtime/Moniqi.Practice.dll` | `5328B67C7A64FF24066C01F68348F9D4DE18A2B0090BFD86FBCB471F0CD44A21` |
| `runtime/AnoMech.Tests.dll` | `2C27DCED6F0E8D4144CF44377F1D79A45DD4BFF2CDC6F3848C17EC9E52C4EC27` |
| `runtime/AnoMech.Relay.dll` | `28F26AD3002C6B616017109CEA877E230ADAF1ADDD9F97040F641A279B1A5D05` |
| `bridge/ControlBridgeTests.dll` | `CFD74849B06BECB8BCC9E870F7DCA376EDB3C1227CCDF3CA22A46F4DA751585B` |
| `bridge-tests/test.trx` | `8A15B76827565EAC87A0DD98BCA7C5451F9E0AD0EECA65A8E7906DE8276F7231` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `7EAA0E40B45D063F892EFC4E8F6D1CFF30EF50D9298D846EE06D3EED2481ABC9` |
| `src/Native/JobEngine/Generated/job-engine.js` | `72E3B634ADC6D2C0A8F257F12EBF487AAB861D0FA017A8A86C0DFB476877F5B4` |
| `engine/graph.json` | `ED90E3AB9E923ACB157D05443ED3D6141F47ACC1DF231E587B3C7626CB05C82A` |
| `engine/cases.json` | `E972C215275AF64F924BD020876B498D0076462C71C7A4B4599BE38F6DB84B47` |
| `core/filter.txt` | `81D7B49B33BF783F6501A2FE07A0934F6A0A6F644C6EFCB7C299C4F472AFC4AC` |

#### Direct hit text (2026-12-17 JST, 0.8.67.0)

**Cause.** The 03:48:39.488 JST training record for action 7426, sequence 769, reports 73,986 damage, critical and direct flags both set, and target HP 49,576,211 to 49,502,225. Version 0.8.55 separated release and impact. Version 0.8.56 suppressed repeated animation with a periodic health notification that lost the direct hit's action and flags. [REMOVED] Delayed direct damage now sends a dedicated client display event with the originating action, actor, target, amount and flags. The attacking seat owns the text. HP, timing, actual periodic ticks, AI decisions and the pinned upstream source remain unchanged in this correction.

[DEPRECATED] **Local installation.** Build `db265286-675d-41a4-adf8-700c7ea6c364` was installed on disk with its matched console. See `Builds/FieldReview-20261217/manual0867-local/` for the selected manifest, installation and distribution receipts, backups, loaded snapshot and test results. The active client reported 0.8.66.0 in training and was left uninterrupted. Client appearance, position, timing and remote playback remain unverified. No external publication or 1.0 qualification.

**Focused checks.** The packaged plugin and test binary ran `FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~CombatComboHealingTests|FullyQualifiedName~CombatResolutionPeriodicTests|FullyQualifiedName~DamageFlyTextTests|FullyQualifiedName~PacketReplayTests` with `NUnit.NumberOfTestWorkers=0`. 224 executed, 224 passed, zero failed, zero skipped. The manual cases use representative actions and a fake client at both levels. The PacketReplayTests filter matched no fixture. No full encounter or ControlBridgeTests run for this development change.

<details><summary>0.8.67 SHA-256</summary>

```text
B434050278B5AA2F8C2202CE450D5C21BC286A578B4C31AEA0FE926A63D5C22C  test-bin/Moniqi.Practice.dll
9161232C4A8027B82758B836915E31932A35ACAF64BDF6B494165C62544691DC  test-bin/AnoMech.Tests.dll
65E446BEFC89E9822DBB336BA40CCB6355540B8D00C160DC15CD84D52639D14B  dist/Moniqi-Practice-Windows.zip
BE9184CD9C273FF5062C2E3F3FADC35B071946A71000F4F2F1A5D4FAB9728335  dist/PracticeConsole/MoniqiConsole.exe
62A1AC4008220639227BF683AFCC4457648629026ADBD5A4D19A953A5677E933  dist/PracticeConsole/Moniqi.Practice.zip
```

</details>

#### [DEPRECATED] Resurrection presentation (2026-12-17 JST, 0.8.66.0)

The local client reported build `10cd16fe-f850-4756-b216-1471e2c6d46f`, runtime `647f7f89-e005-49bc-9038-c85f8e508f63`. Console `v0.8.66` showed a connected client. See `Builds/FieldReview-20261217/manual0866-local/` and the [resurrection contract](Combat/RESURRECTION-BRIDGE.md#presentation-2026-12-17-jst). The shared release targets the fallen actor. The recipient fades to black after accepting and the restored actor plays the client rise timeline once.

**Local Eden P1 observations.** White Mage raised the manual Summoner. Acceptance at encounter time 57.269 preceded recovery at 59.771 by 2.502 seconds. The screen went black and faded back to the prone actor rising in gold and white light. Timeline 77 was present at 03:35:02.864 JST. Recovery yielded 29,838/149,191 HP, 2,000/10,000 MP, status 43 for 100 seconds and status 418 for five seconds with movement unlocked. A second death away from marker C at (0, 15) showed the beam, gold impact on the body, the status notification and the prompt. That offer expired without acceptance. The session ended offline with the original Lv.100 Summoner and no pending restoration. See `first-events.txt`, `field-events.txt` and `afterfield.json`. Audio, frame timing against a reference recording, other casting jobs and room playback remain unverified.

**Focused checks.** Both 0.8.66 and 0.8.65 ran their own packaged VSTest binaries with `FullyQualifiedName~Resurrection|FullyQualifiedName~CombatHolmgangBridgeTests|FullyQualifiedName~CombatDeathProtectionBridgeTests|FullyQualifiedName~CombatHallowedGroundBridgeTests|FullyQualifiedName~Superbolide|FullyQualifiedName~LightRampant` and `NUnit.NumberOfTestWorkers=0`. Each run passed 130 of 130 with zero failures and zero skips. These were development checks only. No full encounter regression, ControlBridgeTests qualification or new release freeze was performed.

<details><summary>0.8.66 SHA-256</summary>

```text
91B7260FC8C45F1C10A9D33292812D9700A07001A7521B5BCC1E789A34BA1808  test-bin/Moniqi.Practice.dll
6C41884B79D8F6A6E53ABD0B01F0B0CCA8BB4B2BF28E8835DDE14FE840A5AD36  test-bin/AnoMech.Tests.dll
307C82A2E37A1D79510D13AD4D1CD5A99E0FC8D896AD787209199B2BAFD2735F  dist/Moniqi-Practice-Windows.zip
461398C1BF33CCE67140F8F165BD1E31B6C2EB259FAF8E5866CC1A06697C7AFD  dist/PracticeConsole/MoniqiConsole.exe
6A1041386789E55925FA2F7A237F33496AFF78BFF853A55131C57511411BCF54  dist/PracticeConsole/Moniqi.Practice.zip
```

</details>

#### [DEPRECATED] Recovery state and targeting (2026-12-17 JST, 0.8.65.0)

Build `b0abc949-3cce-4f80-ae39-d3800f57ab94`, runtime `5527e931-45b6-45f6-a060-856f73a3a216`, kept tank protection separate from resurrection penalties, skipped dead targets in Light Rampant status delivery and checked the caster's actual level. In local Eden P1, acceptance at 35.957 preceded recovery at 38.466. This check predated the fade and rise presentation. See `Builds/FieldReview-20261217/manual0865-local/` and the focused filter and results above.

<details><summary>0.8.65 SHA-256</summary>

```text
D575049F47AE3A283A572CAF56BCE577B62B3EAF29B442B0B1ED998DCD27FCB3  test-bin/Moniqi.Practice.dll
C3F1A11878246EA44987684FEDDD9F10918C736DBAA03C330C9337538D83F37F  test-bin/AnoMech.Tests.dll
4C83D3B5857324E73BFD0C4DE43760DC8A6B2202A330C28D2650F9A5B694050D  dist/Moniqi-Practice-Windows.zip
D1A52137C94761FF5B3C9884F045DC9351C57995D87E7D5B9000F9B960FE82DD  dist/PracticeConsole/MoniqiConsole.exe
0D7D7D2BE9C4CCA4714C67480119AF53D28B6A3C31A9C6EB56F3831EE45293A7  dist/PracticeConsole/Moniqi.Practice.zip
```

</details>

#### [DEPRECATED] Healer delivery and player confirmation (2026-12-17 JST, 0.8.64.0)

The local client reported build `e2a28cd4-f7d2-4efb-bf57-f7d6569f676d`, runtime `e75294fe-4e67-4d62-85ab-d028d9be05e5`. The Eden and Dragonsong healers reserve Swiftcast for the selected target and check planned travel before starting a long cast. See `Builds/FieldReview-20261217/manual0864-local/`. The packaged VSTest run used `FullyQualifiedName~SwiftcastHealer|FullyQualifiedName~LocalAcceptanceStarts|FullyQualifiedName~DeclinedOrExpiredLocal|FullyQualifiedName~ProtectionRejectsQueue|FullyQualifiedName~ResurrectionCrosses|FullyQualifiedName~ManualRaiseKeeps|FullyQualifiedName~ConfirmedTranscendentPrecedes|FullyQualifiedName~MovementAndReceivedHealing` with `NUnit.NumberOfTestWorkers=0`. All 11 passed with zero failures and zero skips.

**Eden P1.** In a local manual Summoner session, White Mage cast 125 instantly at 03:04:17.948 JST. The player received the Chinese prompt at 03:04:19.150. The client showed both buttons and a decreasing timer. Clicking accept at encounter time 50.651 produced a confirmed recovery at 53.155 with 29,838/149,191 HP and 2,000/10,000 MP, Weakness 43 for 100 seconds and protection 418 for five seconds. Movement was unlocked. The player died again after the protection expired. Leaving restored the Lv.100 Summoner with no pending restoration. These observations cover local confirmation only.

<details><summary>0.8.64 SHA-256</summary>

```text
5DED20DF372977F87BA846788A15C99994871D474221B545DAD373085CDD41D2  Moniqi.Practice.dll
0B2D527AF48D5F7FC4B2ED8404119AB749FB9B20EE6755CB35DA18584852AE92  AnoMech.Tests.dll
DF751474E67957A03522E3A04E2BB0B3459AD515CC2533A42FB3028463145398  Moniqi-Practice-Windows.zip
6FB2987A689D8003C52E918BB4C7C9E48311806E6FB53394500404C99C0B620D  MoniqiConsole.exe
0AB48B6D11709FBBB3D3B69EF47A124AF7CF142328B6E7FB12436FBCAE8CEC20  Moniqi.Practice.zip
```

</details>

#### [DEPRECATED] Party resurrection and field visuals (2026-12-17 JST, 0.8.63.0)

Local plugin build `70cfab7e-270e-4276-8aff-45e417b0976e` loaded in runtime `da2ade58-28c9-42b5-bd37-6580e0edc3fa`. The packaged plugin adds [party resurrection](Combat/RESURRECTION-BRIDGE.md), shared penalty windows and local ground effect presentation. Evidence is in `Builds/FieldReview-20261217/manual0863-local/`. VSTest ran `FullyQualifiedName~Resurrection|FullyQualifiedName~GroundPresentationTests|FullyQualifiedName~CombatPlayerGroundProbeTests|FullyQualifiedName~CombatPetSettlementTests|FullyQualifiedName~CombatSmnPetSettlementTests` with `NUnit.NumberOfTestWorkers=0`. The package passed 149 cases with zero failures or skips. The focused checks do not establish on-screen effect fidelity or multiplayer acceptance.

**Eden P1.** After the local Summoner died, the two healers started ten long raises between 02:48:30 and 02:49:08 JST. The client recorded movement interruption and no confirmed delivery. The party wiped and the practice session returned offline to Lv.100 Summoner with no pending restoration. This run exposed a gap in automatic healer decisions. It does not establish that a recipient saw a prompt.

<details><summary>0.8.63 SHA-256</summary>

```text
BA6F389FE6477428021EBBB5CCFFAC421272F1D8343148BD6E1FF84B8B918A54  Moniqi.Practice.dll
7E82E7CE9775EA7DF25B99E1D8E20CD0E51DA06E8D088D34BA47A45C328C3C2B  AnoMech.Tests.dll
8778DADEC00E318420532D9A1FDA32E5B91B7C655CDB57FE3756149E8233A0BB  Moniqi-Practice-Windows.zip
AA8DEA8B130AA48C7347198EF10804223967C380E0289F99663021BBD1F680C9  MoniqiConsole.exe
A1E40DB92E0B4ECF197E138596F49E89C06C83CAAC8EF3F3D5D4E991B3A8FA36  Moniqi.Practice.zip
```

</details>

#### [DEPRECATED] Manual input queue (2026-12-17 JST, 0.8.61.0)

**Local development only.** The running plugin returned build `8b81fb21-0254-4735-8c77-bfc6e63e6251`, runtime `40c913a8-c454-45ab-9796-e0c8ada0b3f4`. Console `v0.8.61` connected. The plugin manager retained the startup label `0.8.57.0`. The installed plugin in each of five version folders and the test copy matched the selected DLL. Records are under `Builds/FieldReview-20261216/manual0861-local/`. No source freeze, full encounter core run, ControlBridgeTests, multiplayer measurement or clear attempt was performed for this build.

**Queue change.** The first committed request reserves the pending action for the same damage window, caster and target generations, resolved action and ground point. A second sequence cannot commit that same pending action. An abandoned input leaves the replacement available. The previous failure established duplicate acceptance only. It did not establish a second damage event.

**Automated checks.** Separate VSTest runs used one test host at a time and `NUnit.NumberOfTestWorkers=0`. Both packaged runs had zero failures and zero skips. The earlier development run overlaps the packaged results.

| Report | Exact filter | Passed |
| --- | --- | ---: |
| `targeted.trx` | `FullyQualifiedName~ManualRecastTests` | 71 |
| `manual.trx` | `FullyQualifiedName~CombatAllJobsManualInputTests\|FullyQualifiedName~CombatManualFollowupTests` | 178 |
| `queue.log` (development build) | `FullyQualifiedName~InvalidOrRepeatedRequestCannotSpendTwice` | 8 |

The 63 consecutive input cases cover 21 jobs in Lv.90 training, Lv.100 training and Eden. They submit the second action 75 ms before recast, check the two action sequences and match both HP losses. Eight cases cover invalid, interrupted, duplicate and abandoned requests. The other run covers 168 single-target, area, multi-target and role cases plus ten follow-up cases. The core script's case-name check found all 249 cases across the two reports in memory. Removing `ManualRecast_Eden_DRG` in memory flagged that exact gap. The saved reports remain separate.

**Live training.** All 21 Lv.90 presets and the original Lv.100 Summoner submitted an accepted first attack with matching dummy HP loss. Bard 7406 produced a direct hit of 3,638 and a periodic tick of 672. All six melee jobs produced Bloodbath recovery equal to one quarter of damage rounded down. Full HP limited actual recovery to zero. Injured recovery was checked in simulation. The final state was offline, Lv.100 Summoner, no pending restoration. This repeats the previous first-hit check after deployment. The native input probe does not measure continuous keyboard play, visible animation count, floating text latency or every job action.

<details><summary>0.8.61 SHA-256</summary>

```text
12D612509F6011BBFF83C61566C355DF0B697281B8094A1198C03397EB1F0A24  single-path-candidate/Moniqi.Practice.dll
BFFF538F2505392DAAA1C5854311D54B6CC6B71696BB8E43AD7C609F78A94411  test-bin/AnoMech.Tests.dll
7A01F17F433DB56A048675FAF1003FB69FAF6CC33C18F881EB4DD44FA66C780C  dist/PracticeConsole/MoniqiConsole.exe
93D2EC076EF0FCAEDCB0274E13C884435717C4B334CE9F2B5A31287B564C117F  dist/PracticeConsole/Moniqi.Practice.zip
B9EDD4A560DC1BF6254332335DCDAC906C3463B358A95A4B6694E37CC9378301  dist/Moniqi-Practice-Windows.zip
4A67E850F011954E53DDBEF9A9AB143CC3ACA1E9366547E6611C9D366A7D7FEB  cycle/results.jsonl
E271D45CAFCD7382A246643EAAB385AA3A9A585232A7621A2D0A19202035A71B  bloodbath.csv
6D8932D10A384471439ED448576D5FAFC0778E09B90C41F968680746294A7B2D  targeted.trx
BF31842CA15B8DCF198D5677DF2A5C6FD1A9F446CF7A12BEC065B06F0FA02CDD  manual.trx
39B8BE4CC85AAD5FC2ECCA7CB7D680B8DE03D7BE2A6E6FA99EB2D4EC77DE5299  queue.log
FA1BC92B93D06D78F6C4B36B44F0266989FEE38759F141215CFB0C4DDDE2AE70  restored.json
8E763005AAE9280AECADF80680FF450A911940EEB66E8E0C589277F7FD41746E  Tools/encounter-validation/test-encounter-core.ps1 (at test time)
```

</details>

#### [DEPRECATED] Monk hit recovery (2026-12-17 JST, 0.8.60.0)

Build `a06d5518-2f26-41d6-8726-1f162547110f` ran as `ec556054-e592-4b55-bc7a-dae69cdcc26f`. Movement and hit recovery now use the same Lv.100 Monk selection predicate. Monk's own form 108 previously blocked Bloodbath. The injured model checks all three Monk hits at each level and the opening hit for each other melee job. Evidence is under `Builds/FieldReview-20261216/manual0860-local/`.

`mnk.log` passed 2/2 on the development build. `targeted.trx` passed 370/370 on the packaged build. `recast.trx` passed 69/70 and failed `InvalidOrRepeatedRequestCannotSpendTwice("duplicate")` because the second request returned `Owned`. All three runs skipped zero. The filters below follow that order.

```text
Name=ManualRole_100_MNK|Name=ManualRole_90_MNK
FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~CombatBunshinSettlementTests|FullyQualifiedName~CombatDeathProtectionBridgeTests|FullyQualifiedName~CombatGroundFieldBridgeTests|FullyQualifiedName~CombatJobBunshinTests|FullyQualifiedName~CombatLivingShadowSummonTests|FullyQualifiedName~CombatManualFollowupTests|FullyQualifiedName~CombatMnkMovementAdmissionTests|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatSourceDeathProtectionTests|FullyQualifiedName~CombatTimedSummonBridgeTests|FullyQualifiedName~CombatConfirmedHitRecoveryTests|FullyQualifiedName~CombatMeleeBloodbathUtilityTests
FullyQualifiedName~ManualRecastTests
```

Live training matched HP loss in 22/22 first attacks and recorded nominal Bloodbath recovery for all six melee jobs at full HP. Visual checks covered Asylum's boundary and healing numbers, Liturgy's five stacks and effect, Earthly Star's actor and boundary, and Ley Lines' circle and status. Two support requests for Ley Lines were rejected before a ground request succeeded. The original Lv.100 Summoner was restored.

<details><summary>0.8.60 SHA-256</summary>

```text
29489FB4C01868F30883FC8543171E3C58DC0D160C85950C790C62E4D354337F  single-path-candidate/Moniqi.Practice.dll
8C2F9E97E6758BFDD216C12F355CCF417E27B3060EB0659F03A3A4A8513580B9  test-bin/AnoMech.Tests.dll
56EE8C0F62C84B62A5C15CBC2C7A51A880DDF1F32BBE178B21E22CDA1793C03C  dist/PracticeConsole/MoniqiConsole.exe
497C63A2EEE5B3460BA68043A3A22A70F8623038C397D84A326AA2872A4A780C  dist/PracticeConsole/Moniqi.Practice.zip
8771BE488AB0082835228D3C3C4A5B6D9BB35D30728861064E692CB4AF7AC3E8  dist/Moniqi-Practice-Windows.zip
4A67E850F011954E53DDBEF9A9AB143CC3ACA1E9366547E6611C9D366A7D7FEB  cycle/results.jsonl
2EA1DD9BF4621EF46DEF88599CDB2B50E651405073648BE51495E758920FC999  bloodbath.csv
8AA58019BDDFB28AD740E251C22C82464D893B413A16FBAC76543F2295764CDB  targeted.trx
12BFC7FD18B94174DF8B6539ADAC6C6493A74B0FE92791264DF2E1A13EEB5197  recast.trx
9EA96F2F3C0150C290D34B81B3E7E6C8DDC939A1A500682E4E1D8F9412DA34C0  mnk.log
557F31F56832A87FC37044D2CFD8FC7BBFA0B999B43E3E9052201A821A79E035  restored-ley.json
57628257EFEF5386DCD59BC09AB2D71F43B82D7A4BB11AB21A208AE329909FE8  Tools/encounter-validation/test-encounter-core.ps1 (at test time)
```

</details>

#### [DEPRECATED] Shared manual combat, 21 jobs (2026-12-16 JST, 0.8.59.0)

**Local development build.** The plugin reported build `18a8fb2e-a324-4ced-ba50-fe3a58073588`, runtime `80c3d884-80a5-4d83-be01-76f32178fa0f`. The reopened console showed `v0.8.59` and connected without a pending reload. The plugin manager retained an older startup label. Use the runtime build ID and the installed file hashes in `Builds/FieldReview-20261216/manual0859-local/` for identification. No release freeze, full encounter core, ControlBridgeTests or duty completion run is claimed here.

**Rules.** The pinned Monk source assigned the two later area forms in reverse order. The engine build corrects selection, form grants and Perfect Balance handling for owned Lv.90 and Lv.100 sessions. The source checkout is unchanged by this fix. The shared targeting and settlement paths accept a caster-centred miss for 25767, 16473, 70, 25860, 25866 and 24315. These actions can animate and update form without dealing damage to the caster or a distant target. Other actions with on-hit combo or gauge requirements need independent rules.

**Checks.** The focused run in `focused.log` passed 206 of 206, zero failed and zero skipped. This includes 42 single-target and 42 area cases using manual inputs across both level profiles. The eight focused miss cases in `miss.log` passed with zero failed and zero skipped and overlap that suite. The Lv.90 fixture supplies a preset in place of live equipment. The tests check input ownership, cast and combo state, requested action, animation packet count, effects and HP changes on representative sequences. They do not certify all replacements, live gauges, movement interpolation, independent shadow models or multiplayer latency.

<details><summary>Exact VSTest filters, one worker process and NUnit.NumberOfTestWorkers=0</summary>

```text
FullyQualifiedName~CombatAllJobsManualInputTests|FullyQualifiedName~CombatBunshinSettlementTests|FullyQualifiedName~CombatDeathProtectionBridgeTests|FullyQualifiedName~CombatGroundFieldBridgeTests|FullyQualifiedName~CombatJobBunshinTests|FullyQualifiedName~CombatLivingShadowSummonTests|FullyQualifiedName~CombatManualFollowupTests|FullyQualifiedName~CombatMnkMovementAdmissionTests|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatSourceDeathProtectionTests|FullyQualifiedName~CombatTimedSummonBridgeTests
Name=ManualArea_90_MNK|Name=ManualArea_90_WHM|Name=ManualArea_90_SCH|Name=ManualArea_90_SGE|Name=ManualArea_100_MNK|Name=ManualArea_100_WHM|Name=ManualArea_100_SCH|Name=ManualArea_100_SGE
```

</details>

**SHA-256**

```text
56457E8DA38FCD4F055CA7C99A0D3DA8E790EB5D37FFEFAA6CD728D5F9391CBA  Moniqi.Practice.dll
899ADB635EAD28F8C5FD6289F09581413A4D036303453EC03A2384E551D81C2A  MoniqiConsole.exe
15DABFB3AA2A327AE35DB19276D6F0C824814B8F69F95B851905F803CC48BA81  Moniqi-Practice-Windows.zip
476580B4E64CEC2816A2AFDF2F03847E055B0A2349920C20ACED444E42F7C075  job-engine.js
CA5F1CB0DEB695802C305EFB31DAC2C5508E431802E971EE015899C239439896  manifest.json
2563B2466B8AC993ACB722B61DC05ABDC85AF7D7624A7B64816735F2F10E1D38  focused.log
```

**Later development checks on 0.8.59.** `Name~ManualRole_` initially passed 42/42 in `role.log`. `Name~ManualGroup_|Name~ManualFollowup_` passed 52/52 in `group.log`. After adding injured Bloodbath checks, `Name~ManualRole_` passed 41 and failed one in `role-final.log`. `Name=ManualRole_100_MNK` reproduced the failure in `mnk.log` (0 passed, 1 failed). All four runs skipped zero. The later test additions are outside the original 206-case checkpoint.

Live training matched 21 preset first attacks and the original Summoner's first attack. Snapshot to application took 0.49–1.29 seconds in the preset records. These times exclude visible text rendering. Eleven support requests were accepted, including the four tank protections, White Mage actions, Eos, Earthly Star, Ley Lines and Reassemble. Superbolide reduced HP from 84,610 to 42,305. The original Lv.100 Summoner was restored.

<details><summary>Additional 0.8.59 evidence SHA-256</summary>

```text
3C6732873BD5EB16F0C6C5A33AC648F0FBB73D7B2696F68CFE5219389944EFAB  role.log
76308E8302449E4B6C4006EB66321640259C900398ADEE0A162F927BFF51F55D  group.log
FBB1E9FA04109DA58CBA6C37E82EAA84498CD467FEEF93457A03803D09E481C8  role-final.log
BB9D7FAEFBCD19D89F61C4ED79AC11E3E2F74A40A898D6FF90EC0AF3B2A694FA  mnk.log
7F57145D4C0834AAC5AD91803C6C1D6D66F4D9094545888BC5FA1150DE39A8E9  cycle/results.jsonl
89118C728E519A93E63CD8F3FF614AE63CF0B3845565E88D19DC793771F3EB45  first/results.jsonl
6A28E0223027C27266B6E568AC2C0BA1949BB1580598F100F9FBD4F06F50E27A  support/results.jsonl
5A599DF8386C44D2363AF4F8621BE91E66E565F52D18E658668E43937C8A7BF8  first-impact.csv
```

</details>

#### [DEPRECATED] Shared manual movement, effects and presentation (2026-12-16 JST, 0.8.58.0)

Build `508a497c-3250-4402-aacc-ac888ccd5340` used shared targeting and movement for returns to fields, gap closers and retreat actions. It updated field occupancy, stun and rescue handling, summon facing and effect sources. A trace of Gunbreaker action 36934 showed a second animation with sequence zero following sequence four. The managed bridge now suppresses the extra unowned zero-potency manual notification while keeping actual hits and periodic events. Position changes still use instantaneous movement. Bunshin hit feedback does not supply a separate humanoid clone.

`Builds/FieldReview-20261216/manual0858-local/initial164.log` passed 164 of 164 with the first filter above before the area cases were added. `Name~ManualArea_` in `aoe.log` passed 40 and failed both Monk cases. Both runs skipped zero. The subsequent correction belongs to 0.8.59. The live training run confirmed first-hit HP loss on all 21 Lv.90 presets and on the original Lv.100 Summoner, plus 11 accepted support or ground requests. Superbolide changed HP from 84,610 to 42,305. The original job and level returned with no pending restoration. These checks cannot verify every rendered effect.

```text
18EE0793A57CABDDD78769EA8E0C57409BB91F902900721268ACD4A9A0FB4EB4  Moniqi.Practice.dll
74F805988378E896D3618BE97C6ECBBBFBB174289D0A2B4FC030B7A83595F1FC  MoniqiConsole.exe
F0B8E59AC89D83F4E44BD372219C1FAE2B05D26C96C1EED92B192E3590D853AD  Moniqi-Practice-Windows.zip
```

[DEPRECATED] Local build 0.8.57.0 (`e640adc1-4e99-477b-8336-5ac5a202750a`) was an intermediate installation. It is superseded by the builds above.

#### [DEPRECATED] Shared action feedback, tank protections and field effects (2026-12-16 JST, 0.8.56.0)

**Local installation.** Installed build `e0f703bf-65b0-4eee-a323-ab0fb41d7472`, revision `639330254776910102`. All 20 installed plugin DLLs and 20 distribution files matched the selected package. The game still reported `0.8.54.0` (`0a772dcc-142c-4974-a445-33577267e42a`) in `training`. Both running processes were left intact. Reload the installed plugin and restart the console when idle. `Builds/FieldReview-20261216/manual0856-local/` contains the selected manifest, loaded snapshot, install and distribution receipts, build logs, `dist/` and `before-install/`. [DEPRECATED] `intermediate-dist/` is superseded. No external publication took place.

**Shared combat changes.** Lv.90 and Lv.100 track the action already played for each input. Subsequent matching direct effects use numeric feedback while preserving direct HP settlement and reporting. Separate multi-hit and pet events retain their own handling. The embedded job engine now identifies Assize party healing. The shared targeting path separates hostile and friendly recipients for Assize and Pneuma. Salted Earth ticks evaluate the current occupants of the original area. Its follow-up and Earthly Star detonation use the placed area. Added Living Shadow presentation and pursuit, stationary Bell and Star props and disposable world-space field boundaries. Updated Asylum, Sacred Soil and Bell recipient and trigger handling.

**Protection rules.** Ordinary and periodic damage use the tank protection policy. Superbolide reduces health above half to the rounded-up midpoint, leaves lower health unchanged and blocks eligible damage for ten seconds. Hallowed Ground prevents shield consumption on immune hits. Holmgang retains a one-HP floor. Living Dead tracks lethal entry, healing progress and the remaining protection window. Its healing threshold uses maximum health at entry and nominal healing. Legacy Dragonsong behavior outside the owned model remains simplified.

**Evidence limits.** Regenerated the engine and compiled the plugin and console with zero errors and six and one warnings respectively. No freeze, test filters, regression runs or live combat checks were performed. Native animation count, flytext timing and critical/direct style, remote visibility and tank transitions remain unverified. The field boundaries are rendered overlays. Persistent native effects are incomplete. No release acceptance or all-job coverage is claimed.

**SHA-256**

```text
0429C5431EDDAA0526855C877701D21C38A7079384175FA059D35A73BC659B22  Moniqi.Practice.dll
05051A55A4EBE6EC85213F1D73D313ACE4CF0CFE4DC49A5D6CC5FB919C60B0AC  Moniqi.Practice.zip
2F506EEF92770D6C43637030338A1B1F196535B33EEE8B5816AE76CEA779EF1B  MoniqiConsole.exe
37F718AB36B469102A348AA0D756E3BF4B2B8CFFC93AB9916C9D833A2D92AB98  Moniqi-Practice-Windows.zip
3281D5AD81ECDA29984DD00983DD9985C235A3940786696B40FDAA0435590052  Moniqi.Practice-legacy-console.zip
43811485B795FD96F830833CA6486A315F4B8E43D6ACF28B44F310916803E296  job-engine.js
```

#### [DEPRECATED] Player hit presentation and scheduling (2026-12-16 JST, 0.8.55.0)

**Local installation.** Installed build `37ce82c1-0529-4990-a2e7-277563a48dc3`, revision `639330223564105429`. All 19 installed plugin DLLs and 20 distribution files matched the new build. The running client was still using 0.8.54.0 during training. The practice session was left intact. The updated console is installed on disk. See `Builds/FieldReview-20261216/manual0855-local/` for `selected.json`, `loaded.json`, `hashes.txt`, build logs, `dist/` and `before-install/`. No external publication took place.

**Changes.** [REMOVED] The local combo impact no longer clears its presentation target. Eligible Lv.90 and Lv.100 local direct attacks acknowledge the release with unchanged target HP when the input completes. Matching impacts keep the recipient and damage flags, suppress a second animation and confirm the resulting HP at the original application time. Specialized composite, pet, ground and three-hit responses retain their own handling. Between 100 ms party batches, batched player and manual network seats can advance on the first frame when their next source event is due. The ordinary batch consumes only the remaining elapsed time. Source timing data, damage formulas and AI choices are unchanged.

**Evidence limits.** The plugin compiled with six warnings and the console with one warning, both with zero errors. No freeze, test filters, regression runs or live combat checks were performed. Native flytext latency, animation count and network presentation remain unmeasured. This development installation does not establish release acceptance.

**SHA-256**

```text
9CBEB5A0DF0041F9B30493CB9FC4F7D0EFC9565784BC5F52AD52615497A86D97  Moniqi.Practice.dll
88BEE643C5B50BD49B4F49752D759EA7541924FDEBE9CF9CC8959687FEA66E4D  Moniqi.Practice.zip
EB952296E7F0C2D3AA4D1B4F0463C848402A67818CE9648AB1F06238D1576A3B  MoniqiConsole.exe
A22EAC7276728ACC9765DC4090E7D9A51F352B673B9784410FFC8AF7A8002661  Moniqi-Practice-Windows.zip
D34976F84D5AD0883FD86734F4B356F972EB46488D9677D1940DEDC187562DEF  Moniqi.Practice-legacy-console.zip
59FEA998CC9B968900442BC306D0E8961CEE8A68761A2D082AF21356BE69A0F0  job-engine.js
```

#### [DEPRECATED] Manual control and shared room queue (2026-12-16 JST, 0.8.54.0)

**Local installation.** The game loaded build `0a772dcc-142c-4974-a445-33577267e42a`, revision `639330213141109411`, runtime `97a4d65d-7400-46e2-b9c9-39fd87879144` in the inn. The restarted 0.8.54 console showed a connected client. The plugin manager retained its 0.8.31 startup label. All 18 installed DLLs matched the candidate and the console and distribution files matched the local package. See `Builds/FieldReview-20261216/manual0854-local/` for `selected.json`, `loaded.json`, `hashes.txt`, the logs, `dist/` and `before-install/`. No external publication took place.

**Changes.** The local player queue takes priority over new AI requests. The shared queue admits eligible buttons up to 0.5 seconds before unlock and preserves the issued button, skill replacement, actor lifetime and target. A raise binds to one death. Each remote player has a separate queue with pull and ownership checks. A remote cast needs its own completion and can be interrupted before unlock. Both Dragonsong seat types use manual targeting and job admission independently of AI resource reservations. Eden resolves peer casts using the accepted replacement and requires coordinates for ground actions. Player-controlled seats keep player model settings during assistance. The shared target helper separates the selected actor from party effect recipients. Existing AI choices and recommended lineups remain in place.

**Job effects.** Rebuilt the embedded engine with death and revival synchronization. Changes include Monk movement, Dancer finishes without enemies, Warrior weapon-hit recovery and registered shield coexistence, and Gunbreaker shield transfer. The copied Brutal Shell uses the confirmed remaining amount for a separate 30-second shield. This amount and the fallback absorption order remain assumptions. Existing restrictions on adding a healer shield after another shield remain in force.

**Evidence limits.** Development build only. The plugin compiled with six warnings and the console with one warning, both with zero errors. No freeze, test filters, regressions, field runs or combat acceptance were requested for this iteration. Job-by-job and network behavior remain unverified. An earlier 0.8.49 chat message reported a stopped incoming hit because the original recipient or exact shield state was unavailable. The message alone cannot identify the failed condition. Keep that incident open.

**SHA-256**

```text
56ABE5EB427FECE96489E189B99FE00A80ECD95B81A52234AC8309158194E41B  Moniqi.Practice.dll
AAC2C1482209963324C77B5A9C240B229F97CD7CD4AD88909F29E16F7798DD5B  Moniqi.Practice.zip
4EB16AAB650A05CC0188F603D73880A1ADB02A85C8F16ECDADD061B857F5EE5E  MoniqiConsole.exe
811875A77A6D530A097C11563516580CDDC4E7B0BA5DC4A68BC9130EE6C9A04D  Moniqi-Practice-Windows.zip
24F343DC395116DEAD2410D8562B73B84B315EC9C312198E2A6CCADDFDE0DD90  Moniqi.Practice-legacy-console.zip
59FEA998CC9B968900442BC306D0E8961CEE8A68761A2D082AF21356BE69A0F0  job-engine.js
```

[DEPRECATED] The intermediate `0.8.53.0` build `d7482716-d12a-4581-8bc4-06814d4c19dc`, revision `639330208545794272`, replaced 0.8.52.0 and loaded as runtime `10e81689-4c67-41d2-9183-ffb2b5d51bd5` before the remote queue change. Its previous installation, hashes and runtime receipt are under `Builds/FieldReview-20261216/manual0853-local/`.

#### [DEPRECATED] Shared player combat package (2026-12-16 JST, 0.8.52.0)

Local build `931b2c8a-a28a-436e-bc5c-d81730d75973`, revision `639330180090067754`, is staged in `Builds/FieldReview-20261216/manual0852-local/dist/`. The parent holds `selected.json`, build logs and `before-install/` with the previous local installation. The installer replaced `0.8.51.0` (`95f51a82-cce9-42e1-aab8-0ccf163474ca`) after checking its identity and revision. All 16 installed DLL hashes matched the candidate. Console files and local distribution archives were synchronized. No external publication took place. The paused Eden session still reported `0.8.49.0`, runtime `bf526a5e-4c23-426c-910e-cdc07e0987d2`. The running console was left open at that checkpoint. The later inn reload superseded this installation.

[REMOVED] The Lv.100 player Dragoon AI no longer switches to a separate kit for combat settlement or uses a second weapon clock. It still consults kit timing metadata when selecting actions. Training and Eden use the same Lv.100 player profiles. Dragonsong and synchronized training retain their Lv.90 contracts on the shared job engine. Existing AI rotations and recommended rosters remain unchanged. The shared manual queue retains the accepted button, replacement, sequence and target across short recast waits. Follow-up status mappings include Scholar, Dragoon, Ninja and Dancer. The local adapter defers a due Dragoon swing during a planned hold. Dark Knight can retain a live registered summon target when manual autos stop.

Warrior recovery uses confirmed hits. Nascent Flash grants the linked recipient the additional reduction for the first four seconds of its eight-second link. The 400-potency Stem the Tide shield uses the exact shield ledger. Its application is still declined when another tracked shield is present because combined absorption order is unverified. This package does not establish complete manual coverage across all 21 jobs.

Compilation completed with six plugin warnings, one console warning and zero errors. The package is unfrozen. No test filters, test runs, field pulls or release qualification were performed at the owner's request. Test sources were updated for removed kit APIs and have not been executed. Prior results apply only to the builds identified in their receipts.

| Local artifact | SHA-256 |
| --- | --- |
| Plugin DLL | `E474F690D9285CB1BA48E5915BEF6964A5DC1CD30D3652E00B5AB8204D915201` |
| Plugin archive | `FA7D24567532FEC212C417677799D279818A605E3AD84228CA440B652602F513` |
| Console executable | `8EA2643DC5C6A952D4F9977A06DD927AB3D1B547ECBA78B59FAB14CC7BCEE485` |
| Windows archive | `3229F07AED3E69F77ACE6F78DE129D96F494D345C59933A3315816D6B6F86B8D` |

#### [DEPRECATED] Local manual combat package (2026-12-16 JST, 0.8.50.0)

Build `6f6b4ce7-5c15-491c-a1e9-b25dad2dd84e`, revision `639330150209627745`, is staged under `Builds/FieldReview-20261216/manual0850-local/dist/`. The parent directory holds `selected.json` for the current console release and `before-install/` for rollback. The local installer synchronized all 14 plugin DLLs. The console executable and local package archives were replaced and their hashes checked. No external release was published. At the post-install check the game was running Eden on `0.8.49.0` (build `a3bf65f6-54cb-415b-a6b4-d8735e82ec44`). The active run and existing console process were left undisturbed. Reload the plugin and restart the console after the duty to activate the package.

The 0.8.49 Warrior trace in `war.log` records hits for 16465, 25753 and 3549 before Thrill of Battle. A rejected vital write followed at 19:16:40.409 JST. No subsequent party hits appear in that trace. The new build handles controlled local-player writes without a job override and distinguishes rejection before a write from an uncertain outcome. It retains request identity, button transformation and targets across the manual queue, separates early presentation from hit settlement, and adds 19 tank and two Dragoon status mappings. Other changes cover sprint, hit recovery, mitigation and knockback resistance. AI rotations were left unchanged.

The plugin built with six warnings and the console with one warning, both with zero errors. This local build is unfrozen. No test filters, regression suites or live combat runs were executed for this package at the user's request. Full manual coverage, the precise shield behavior for status 2680 and the reported symptoms across all four tanks remain unverified. Earlier checks apply only to their recorded builds.

| Local artifact | SHA-256 |
| --- | --- |
| Plugin DLL | `46DDA70D4E77655A54D5A541A263E25DB502AB492AACA5A76F1E973A1B84F3EF` |
| Plugin archive | `ADB165EF31362DB7222FE62FB2A9E46E3E636C322B35277D173BD0D19EA1AEBF` |
| Console executable | `8DA6F12A3BCAA7910E09589FFBC7493AFF0FEB13B6E09BEF9ACCF90BB9A8758C` |
| Windows archive | `5AB65123C5A4868CAD7942D807E446606666137D3A17E2D4F778A95D8DDC62B9` |

#### Local manual combat package (2026-12-16 JST, 0.8.49.0)

Build `a3bf65f6-54cb-415b-a6b4-d8735e82ec44`, revision `639330119159510559`, is staged under `Builds/FieldReview-20261216/manual0849-local/dist/`. Use `selected.json` from the parent directory for the current console release. This build supersedes the first local 0.8.49 package. On 2026-12-16 JST the local installer synchronized all 13 plugin directories. The game reloaded this build in the inn as runtime `bf526a5e-4c23-426c-910e-cdc07e0987d2`. The restarted 0.8.49 console reported a connected client. See `loaded.json` and `before-install/` beside `selected.json`.

The shared manual path resolves upgraded and transformed buttons, selects the caster for self actions, queues eligible inputs up to 0.5 seconds before readiness and reports accepted combos before hit settlement. Lv.100 manual Dragoon uses the shared job model and gauge. The dedicated Dragoon kit remains active during AI control.

The plugin and console compiled with zero errors. The local installation is unfrozen. No test filters, regression suites or field runs were executed on this build at the user's request. Earlier checks do not establish per-action coverage for this build.

| Local artifact | SHA-256 |
| --- | --- |
| `Moniqi.Practice.dll` | `594F572E6F478322A727E61121CE5271E33A0B2252259A5D364075EB535A9A63` |
| `PracticeConsole/Moniqi.Practice.zip` | `042C6F07A4A183DF334C8D893C80A11E1A827A083F093AAB24D0BA13190D1C5A` |
| `Moniqi-Practice-Windows.zip` | `7117FD6B1102BF66E939742086E014D2327B11E18E059E60CEA8164279B0B9AF` |

#### Manual recast development checks (2026-12-16 JST)

In `AnoMech-Debug-20261216-182427-1180C9.log.gz` from 0.8.48.0, Eden P1 input 24 for Flood of Shadow (16469) reached the client at 18:24:22.995. The manual path declined it at 18:24:22.997 with `job-not-ready`. The preceding and following hits dealt 8,265 and 8,878. The 27 ms remainder below comes from the reproduction, not a timestamp measurement of the client's cooldown.

[DEPRECATED] Waiting for model readiness before every press does not test a native request accepted around the recast boundary. The shared manual path retains one eligible instant or cast start for up to 0.5 s, requires its matching completion and updates MP after completion. A follow-up source change checks the original resolved key and target again at unlock. That additional check postdates local package `a3bf65f6-54cb-415b-a6b4-d8735e82ec44`.

These are separate, unfrozen development runs under `Builds/FieldReview-20261215/manual0849/`. Hashes identify the result files only. All used `NUnit.NumberOfTestWorkers=0`.

| Result | Filter | Executed | Failed | Skipped | TRX SHA-256 |
| --- | --- | ---: | ---: | ---: | --- |
| `red2.trx` | `FullyQualifiedName~ManualRecast` | 3 | 3 | 0 | `7D78FEAFDE7AE5FABB707CCF3FA0F46952CACC1DFF4E13F5F7686E2F7DA02C7A` |
| `matrix2.trx` | `FullyQualifiedName~ManualRecast` | 45 | 0 | 0 | `5926D4566EBFCC6816E792FFB5296632559898D25A74EF0E48F80D942B4EF009` |
| `preset2.trx` | `Name~ManualRecast_Training90` | 21 | 0 | 0 | `9C01C77AB49EE81E0B9DA883DF03D48F99B23E0A2A2F60961487D65CCDFF3BAA` |

The initial failures covered 16469 into 16469 or 16470 at 0.973 s and 3617 into 3623 at 2.43 s. The corrected fixture checks two hits and, for consecutive MP spenders without Dark Arts, 10,000 to 7,000 to 4,200 including one 200 MP tick. The other 42 cases in `matrix2` use representative player inputs for each job in Lv.100 training and Eden P1. `preset2` covers Lv.90 training presets with a substitute for native gauge publication. These runs do not verify the later queue guards, AI handover, live hotbar, every action, Dragonsong or any installed binary. The later source separates the dedicated Dragoon AI kit test from the Lv.100 manual job matrix.

#### Local manual test installation (2026-12-16 JST, 0.8.48.0)

The local client loaded build `0179a583-b42a-4402-9360-5aba86a78d0a`, revision `639330086424201638`, runtime `24c1daca-bdad-4e06-939c-fad387d7ad29` after an idle inn reload. The console confirmed the connection. The installer synchronized all 12 practice directories. The plugin manager can retain its startup folder label. Check the runtime build ID. The package and backup are under `Builds/FieldReview-20261215/manual0848-local/` with `selected.json`, `loaded.json` and `before-install/`.

| Local artifact | SHA-256 |
| --- | --- |
| Pre-build source inventory | `F5A908C4B357D78AC6E58A8FEAE867EEA2E83A9704F55AB0FC1E31F483628BCA` |
| Practice DLL | `1180C93D15678558A5F27E320C6B3805D02794BCFC9DF03E8B805995DBFC96EB` |
| Practice ZIP | `CBF2739AB686506980B5F90880CE5018D9E9894940056BD15C674B549A09079F` |

Scope is local build, installation, file verification and live connection only. The owner will perform training checks. No new test filters, duty runs, release qualification or external publication. Review Dragoon Life Surge consumption and Drakesbane prerequisites and Sage party barrier callbacks and per-target Holos cleanup separately. Earlier test counts apply only to their respective binaries.

#### Manual targeting and job feedback (2026-12-16 JST)

The shared manual targeting path uses actor positions and hitbox edges for circles, cones and lines. Preserve primary target order and check secondary targets again when a cast completes. Encounter modules still decide target availability and HP gates. Manual Ninja seals retain the adjusted action ID through room and assisted input. Confirm shadow hits per target and credit Ninki once per confirmed attack. Red Mage can spend the three ranged sword actions during Manafication. Scholar can use the transformed Emergency Tactics action during Seraphism. Native charge recovery and job gauges now follow the corresponding simulated resources, including Reaper cleanup at the end of Enshroud. Existing AI rotations and party choices are unchanged.

Both development runs used installed CN data, Release `AnoMech.Tests.dll` and serial `dotnet vstest` with `NUnit.NumberOfTestWorkers=0`. The local receipts are in `Builds/FieldReview-20261215/`. The selections overlap and cover different binaries. Neither run establishes a release freeze, deployment, live HUD behavior or a full-duty clear.

- `manualarea-final.trx` ran 299 tests with 299 passes, zero failures and zero skips. The 79 training combat cases include all 21 jobs with Lv.90 presets, Lv.90 equipment fixtures and Lv.100 inputs, plus focused checks including multi-target hits and movement during a cast. The selection also includes five training numerical checks, 43 shared-job checks and focused room, assisted input and encounter checks. In one simulated eight-seat room the seven guests dealt 40,797 damage in total, matching the host target's HP loss. This does not measure latency on eight devices.
- `manualarea-clocks.trx` ran 33 tests with 33 passes, zero failures and zero skips after adding the Dark Knight and Machinist summon clocks. The Release build reported 16 warnings and zero errors. The selection covers 27 gauge checks and the six training variants for these two jobs. Count down from successful acceptance in simulation time for Living Shadow (22 seconds) and Automaton Queen (12 seconds). Queen Overdrive closes the timer early. Attack counts, Darkside and Overheat remain independent. The 299 checks predate this change.

SHA-256 by development run

| Artifact | `manualarea-final` | `manualarea-clocks` |
| --- | --- | --- |
| `AnoMech.dll` | `3A9376E8072DB709A009D0704D015365878161534DFA551E510F787CD171483F` | `C83E1ECD23E12634C3F0DE2D6CF4EEDE57F8B4A1D42808674433209DCA4CC55C` |
| `AnoMech.Tests.dll` | `4216EAA2F7F6A61FCB0E40A3D51A904644D3DC9219828A2D513273E7C57518FF` | `B93D0926219001AC354C8E7232765D2D33A49FF03189460F26764C7CA8C764E6` |
| `AnoMech.Relay.dll` | `B0B32B1C237E560747046D2C61500C19925401709427743471C2A63C79D64CCE` | `B0B32B1C237E560747046D2C61500C19925401709427743471C2A63C79D64CCE` |
| `Native/JobEngine/Generated/job-engine.js` | `7BEEB4B6015935C47BDBE1465DEB1232D1AD6DEAAB3BBB43F8B48369E1955256` | `EE8CE0CB5061EB39960FE8984E8785277768BAA973A3FECBCD0B04A13557E375` |
| `Native/JobEngine/Generated/manifest.json` | `2F83456CEE07BB122B56DB0D98FE52F3F016E8F8246A6C6E962062200615E709` | `E62F9E9AF39515D73EBA27A6ED61EFDD31CDF58E112B64BFDB4764DA70004644` |

The clocks build produced Release `Moniqi.JobEngine.dll` with SHA-256 `471B1AAD84A9A3ECE151779EFBFFB814D6E3297807FBB8E3289B99838B3BF9B3`.

Exact `manualarea-final` filter

```text
FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~CombatSyncedJobTests|FullyQualifiedName~SourceRecastMirror|FullyQualifiedName~SourceJobGauge|FullyQualifiedName~SourceDragoonGaugeMirrorTests|FullyQualifiedName~Mnk100NativeProjectionTests|Name~Bunshin|Name~ManualArea|Name~P1AcceptedNativeSelfAreaInput|Name~P1CometSplash|Name~SelectedGuestInstantAttackDamagesHostTarget|Name~ManualGuestNinja|Name~NinjaMudraAdjusted|Name~UpgradedPlayerEffectsAreRegistered|Name~SelectedHealerGuestRestoresHostHealth|Name~EightClientRoomSettlesEachManualGuestOnce|FullyQualifiedName~DelegatedManualTests|FullyQualifiedName~FruScholarEmergencyTacticsTests|FullyQualifiedName~CombatRedMageActionPolicyTests
```

Exact `manualarea-clocks` filter

```text
FullyQualifiedName~SourceJobGaugeResourceTests|Name~ManualTraining100_DRK|Name~ManualTraining90_DRK|Name~ManualTraining100_MCH|Name~ManualTraining90_MCH|Name~ManualEquipment90_DRK|Name~ManualEquipment90_MCH
```

On the clocks engine, `Tools/JobEngineBuild/tests/bunshin.cjs` passed 36 cases, `reaper-enshroud.cjs` passed 12 and `summon-gauges.cjs` passed four, each with zero failures and zero skips. `action-timing.cjs` checked 63 samples across 21 jobs. `advance-equivalence.cjs` compared optimized and full snapshot serialization across 231 advances and omitted 2,688 redundant rows. `Tools/JobEngineBuild/verify-dsr-ninja-mudra.cjs` passed all four standalone and Dragonsong sequence checks. `Tools/JobEngineBuild/audit-action-graphs.cjs` passed 84 of 84 job and level combinations with zero failures or skips (21 jobs each at Lv.70, 80, 90 and 100). The report `manualarea-clocks-graphs.json` checks registered action references and replacements only. It cannot identify omitted actions or verify their effects.

The separate `Tools/JobEngineBuild/verify-additive-rules.cjs` check stopped on missing historical Monk evidence, starting with `Builds/mnk100-readonly.json`. It remains unverified.

Open items include unregistered actions, live equipment inputs and client hotbar, gauge and shadow presentation. The area shadow delays for actions 2254 and 16488 use the owner action delays of 0.71 and 0.62 seconds after snapshot as provisional values. Both have zero measured shadow samples. The owner still emits the visual effect. Confirm these separately in the client.

#### Shared job assembly (2026-12-16 JST)

`CombatSyncedJob` selects effective statistics, attack and healing channels, pet ownership and versioned job policies. Lv.90 uses synchronized equipment or the selected i605 preset. Lv.100 training and Eden share i735 player gear lookup. The existing Lv.100 Dragoon weapon server owns its combos and gauge. Preserve per-actor random streams, existing rotation plans, fixed recommendations and encounter-specific target checks. Training does not require a raid phase to complete Pictomancer color changes or Machinist Wildfire. The party paths route confirmed Sage barrier breaks back to the caster.

These are development comparisons in `Builds/FieldReview-20261215/`, using Release `AnoMech.Tests.dll`, installed CN data and serial `dotnet vstest` with `NUnit.NumberOfTestWorkers=0`. Test counts overlap. No candidate freeze, deployment, live HUD check, multiplayer timing measurement or full-duty acceptance run was performed.

- `synced-before.trx` ran 633 tests before the assembly change. 626 passed, seven failed and none were skipped. The failures covered two Dark Knight field checks, three Dancer checks, the Usurper mirror cones and a countdown cast.
- `synced-focus.trx` ran 115 intermediate checks. 113 passed including all 43 new cases, two pre-existing Dark Knight checks failed and none were skipped. SHA-256 for `AnoMech.dll` was `92E38AEF7CA029172FE505F4FAB91FDCE18CDF5B413580C2A1D41B596A07B645` and for `AnoMech.Tests.dll` was `AD650119E7F42A684408C45C01177A066C83CDC0AEEB3560022FAD315EC0D6DC`.
- `synced-after.trx` ran 676 tests with the same selection after integration. 671 passed, five failed and none were skipped. All 626 previous passes matched by test ID and passed again. All 43 new checks passed. The two Dark Knight field fixtures now explicitly select Lv.100. SHA-256 for `AnoMech.dll` was `4A7723748639BD1593456A2B80BF7E679FA432B4C61436E0610A738140EB0AEA` and for `AnoMech.Tests.dll` was `E7E4DF4C401BF2244CE14FB4C8C06E3CCA6E9E1313C20593788340E2DE0EAF9B`.
- Three Dancer checks depended on a former default lineup. Select Dancer and the recorded partner as required by each fixture. The Usurper observation now includes the 15-second countdown before the 120-second combat sample. The original assertions remain in place.
- The remaining countdown failure was a runtime defect. In Eden the attack selector changed the planned cast (25859) into an instant (16535) while the target only admitted casts that land after engagement. Keep the scheduled spell during preparation and apply the existing attack priority once combat starts. The original countdown assertion is unchanged.
- `synced-fixtures.trx` passed 126 of 126, zero failures and zero skips. This includes 43 shared-job cases, 69 training combat cases, five training numerical cases and nine Eden cases. All seven original failures were checked again by test ID. `synced-policy.trx` separately passed 13 of 13, zero failures and zero skips, covering healer decisions and Dragonsong P1 White Mage and Dragoon actions. Select those partial-class tests by method name. Only these focused selections were rerun after the countdown fix.
- Both focused selections used the same Release SHA-256 values. `AnoMech.dll` was `B4C2B196659BA0954CD0AA72010EA51AEC0CFDEE1B0FC22766C205EA37957F7A`, `AnoMech.Tests.dll` was `0B2DC4534494970A25C0C843CF1223F414BA68668FF138FC614015C021AA9DA6` and `AnoMech.Relay.dll` was `B0B32B1C237E560747046D2C61500C19925401709427743471C2A63C79D64CCE`.

Exact before and after filter (the new fixture did not exist before the change)

```text
FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~CombatAttributeProfileTests|FullyQualifiedName~CombatBarrageSettlementTests|FullyQualifiedName~CombatDreamSettlementTests|FullyQualifiedName~CombatAutoSettlementTests|FullyQualifiedName~CombatPetSettlementTests|FullyQualifiedName~CombatSmnPetSettlementTests|FullyQualifiedName~CombatTimedSummonBridgeTests|FullyQualifiedName~CombatJobModelBridgeTests.Barrage|FullyQualifiedName~CombatJobModelBridgeTests.Dream|Name~UnselectedBarrageDoesNotResolveAmbiguousLegacyStatuses|Name~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|Name=EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|Name=UnreadyOutOfOrderSummonerPressIsDeclinedWithoutLatchingPlayerModelFailure|Name~P1AcceptedNativeSelfAreaInput|Name~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~SourceRecastMirrorTests|FullyQualifiedName~CombatJobStateProjectionTests|FullyQualifiedName~CombatBunshinSettlementTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~CombatSourceShieldFeedbackTests|Name=MachinistWildfireDetonatesOnceAfterTheOriginalTenSecondWindow|Name=ManualSageRecoversOneAdderstingWhenAnAllyBarrierIsConfirmedBroken|Name~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~DragoonKitTests|FullyQualifiedName~DragonsongNinjaRotationTests|FullyQualifiedName~FruNinjaBurstTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~FruPandoraBurstTests|FullyQualifiedName~SeatRotationRoutingTests|FullyQualifiedName~FruPartyCombatTests|FullyQualifiedName~DragonsongNpcCadenceTests|FullyQualifiedName~CombatSyncedJobTests
```

Exact intermediate filter

```text
FullyQualifiedName~CombatSyncedJobTests|FullyQualifiedName~CombatEncounterPartyDefenseTests|Name~TankStatusFactor|Name~HealerSupportFactor|Name~DragoonNative|Name~LeyLinesFactory|Name~PlayerSupportFactory|Name~BenchmarkPlayerBlackMage90|Name~SaltAndDarknessHitsOnlyInsideTheOriginalField|Name~MachinistWildfireDetonatesOnce|Name~ManualSageRecoversOneAddersting
```

Exact `synced-fixtures` filter

```text
FullyQualifiedName~CombatSyncedJobTests|Name~CustomEdenPartyActsAndDancerBindsChosenMember|Name~StandardFinishRefreshKeepsTheSameNinja|Name~CountdownHardcastsHitTheSameOriginal|Name~SaltAndDarknessHitsOnlyInside|(Name~FixedPartySurvivesItsRecordedStageMechanic&Name~Usurper)|Name~CountdownFinishersAndManaficationCombo|FullyQualifiedName~CombatWhiteMageActionPolicyTests|FullyQualifiedName~DragonsongP1UtilityCadenceTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|(Name~FixedPartySurvivesItsRecordedStageMechanic&Name~Fatebreaker)
```

Exact `synced-policy` filter

```text
Name~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|Name~HealerDamageSpellReadsItsOwnEffectOnTheChosenTarget|Name~WhiteMageBloomsOnlyTheLastLilyForScheduledMisery|Name~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|Name~P1NpcLucidNeverPreemptsAnOriginalUsableReadyOffensiveGcd|Name~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|Name~P1NpcLucidWeavesOnlyWhileItsFullOriginalLockFits
```

#### Earlier manual input and numerical checks (2026-12-16 JST)

2026-12-16 JST · Working tree after `0.8.47.0`. No release freeze, deployment or clear run. These checks use the installed CN action data where required and simulated clients. Test-host concurrency was one.

- The Lv.90 Scholar failure occurred when the healing window was projected to `12` and the event-split tick returned `11.999999999999996`. Reconcile only the matching return value within a small rounding bound. Keep the coordinator's existing rejection of real clock reversals and invalid effect payloads. The uninterrupted Scholar sequence exercises healing after barrier consumption.
- A cancelled request previously reported success on a delayed completion. The shared job model now rejects that completion. Local action handling verifies the action and target before applying a response. The Lv.100 owner previously removed a pending input before validating its identity, so a mismatched response could discard the real one. A changed encounter window still retires an otherwise matching request.
- The training sample covers one single-target path per standard job and three additional area cases per level. Both levels exercise the four healers and four casters through interruption and retry. Independent weapon swings are accounted for separately. Four tanks exercise combo recovery, gauge or proc spending and damage. GNB also verifies a barrier, PLD an instant Holy Spirit and SCH a barrier followed by incoming damage and another heal.
- The Lv.90 training harness substitutes the confirmed profile and native synchronization callbacks. The Lv.100 harness uses the shared party model except for the existing Dragoon kit. Projection uses an in-memory gauge. These checks do not certify live hotbar timing, native writes, every action or loadout, multiplayer latency or duty completion.
- The Lv.100 Dragoon test follows two combo branches, checks Draconian Fire grant and use, accumulates two Firstminds' Focus stacks, spends both on Wyrmwind Thrust and continues the combo. For the other Lv.100 jobs the simulated client checks that the active model reaches the gauge presenter after each sampled input. Neither check measures live display latency.

Development runs used Release `AnoMech.Tests.dll` with `NUnit.NumberOfTestWorkers=0`. The runs overlap. The 284-test run preceded the longer Dragoon and gauge-publication assertions.

1. Shared manual, healing, display and encounter checks passed 284 of 284, with zero failures or skips.

   ```text
   FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~CombatPartyBuffCoordinatorTests|FullyQualifiedName~CombatNativePartyEffectsTests|FullyQualifiedName~CombatSourceHealingMagicSnapshotTests|FullyQualifiedName~CombatPlayerModelClockTests|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~SourceDragoonGaugeMirrorTests|FullyQualifiedName~PracticeGaugeRestorationTests|FullyQualifiedName~UserActionResponseOwnershipTests|FullyQualifiedName~SourceRecastMirrorTests|FullyQualifiedName~CombatHitSettlementTests|FullyQualifiedName~CombatComboHealingTests|Name=DragoonConfirmsComboOnceBeforeTheActualHit|Name=EarlySourceCastCancellationDoesNotReleaseOrSpendMana|Name=ExistingLateCancelContractRetainsConfirmedInstantAttackAndOnlyOneRecovery|Name~P1AcceptedNativeSelfAreaInput|Name=CommittedPlayerArrowAcceptsAWeaveBeforeImpactOnlyForTheMatchingRequest|Name=PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|Name~ManualJobDamagesTheOriginalBoss|Name~ManualHealerRestoresHealthToTheChosenPartyMember|Name=ConditionalHotbarReplacementCannotBypassSourcePrerequisites
   ```

2. The expanded training matrix passed all 48 cases. Across the combined run, 130 of 136 passed, six failed and none were skipped. Four Lv.90 Dragoon hit outcomes, one denied hit and one failed confirmation still expected a single response containing the impact. The existing hotbar path sends one immediate combo marker and a separate impact. The revised assertions require the original target, exactly one request acknowledgement, then a single damage or immunity effect without a second acknowledgement. This correction changes only the tests.

   ```text
   FullyQualifiedName~TrainingPlayerCombatTests|Name~NumericHit_|Name=DeniedDamageDoesNotRollOrPretendToHaveSettledAHit|Name=FailedConfirmationRetainsOneIssuedOutcomeWithoutPublishingAConfirmedHit|Name=AreaRecipientsRollSeparatelyUnderOneConfirmedActionSequence|Name=LifeSurgeGuaranteeAndExpiredPartyBuffUseTheFrozenSourceSnapshot
   ```

3. The revised numerical checks passed 130 of 130 with zero failures or skips. These include 84 Lv.90 single-hit cases (21 jobs, four outcomes), four admission, confirmation, area and snapshot cases, and 42 calculator exports. The 48 training cases above were unchanged and were excluded from this rerun.

   ```text
   FullyQualifiedName~CombatAllJobNumericalReferenceTests|Name~NumericHit_|Name=DeniedDamageDoesNotRollOrPretendToHaveSettledAHit|Name=FailedConfirmationRetainsOneIssuedOutcomeWithoutPublishingAConfirmedHit|Name=AreaRecipientsRollSeparatelyUnderOneConfirmedActionSequence|Name=LifeSurgeGuaranteeAndExpiredPartyBuffUseTheFrozenSourceSnapshot
   ```

`MONIQI_NUMERICAL_REFERENCE_EXPORT` produced 180 synthetic vectors per job and level. Both `Tools/CombatCalibration/compare_all_job_numerics.cjs` and `Tools/CombatCalibration/compare_all_job_numerics.py` reported zero mismatches across 7,560 vectors. The retained XivGear module checks base damage and multipliers. Independent rational arithmetic checks the final amounts for direct, periodic and auto damage. The Lv.90 i605 and unsynced Lv.100 calculator fixtures do not establish the inputs chosen by each live skill, BiS loadout, pet or duty. The retained XivGear bundle warned about a missing parent TypeScript configuration but built and evaluated all 42 profiles. Local logs, filters and vector outputs are under `Builds/FieldReview-20261215/manual-1216-*`.

#### Expanded manual sequences and equipment checks (2026-12-16 JST)

The working tree still follows the `0.8.47.0` freeze. All results below are development checks using the same Release runner and one test host. The groups overlap. Logs and exact filters use the prefix `Builds/FieldReview-20261215/manual-1216-spenders-`.

- The selected Lv.90 solo preset now obtains its weapon from the reviewed i605 equipment table without a party bonus. The configured party path retains its own attribute checks. Bard Barrage uses independent arrows. Selected manual Ninja uses three Dream Within a Dream hits. Summoner, Machinist and Dark Knight use the matching owner equipment for pet damage. Tests reject a changed preset and a mismatched owner.
- Manual Machinist publishes Reassembled and Wildfire at Lv.90. Early detonation uses the direct Wildfire calculation without waiting for a boss phase. The test checks one non-critical, non-direct detonation through the old expiry, guaranteed Drill outcomes and five overheated shots. Manual Ninja displays Bunshin stacks and removes the status on the fifth eligible attack. Phantom Kamaitachi leaves the stack count unchanged. Independent Bunshin damage remains unselected because the current separate-hit contract excludes area weaponskills.
- The training matrix contains 24 Lv.90 preset cases, 21 Lv.90 i605 equipment fixtures and 24 Lv.100 cases. The fixtures exercise the player equipment path with composed samples. No live gear capture occurred. Follow-ups cover form, proc and gauge changes, spenders, cast changes, multiple hits and summon sequences. The Lv.90 harness advances active summons in 50 ms frames to deliver attacks before retirement. The observed large-step behavior is a simulation limitation. Pet checks compare formula identity, action counts, targets and HP loss.
- Healer checks cover Tetragrammaton and Essential Dignity charges by level, Aetherflow and Lustrate, Addersgall, Eukrasia, barrier absorption and Addersting. The Lv.100 party owner now forwards confirmed Sage shield breaks to the original caster in training and Eden. The Lv.90 control adapter already drains its queue and the test now runs that tick. A separate Lv.100 ally check verifies partial consumption, final confirmation and duplicate confirmation. No encounter timing, party selection or AI rotation changed in this pass.

1. `combined2` passed 417 of 417, zero failures and zero skips. This run preceded the expanded healer and final Bunshin assertions and the Lv.100 Sage event wiring.

   ```text
   FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~CombatAttributeProfileTests|FullyQualifiedName~CombatBarrageSettlementTests|FullyQualifiedName~CombatDreamSettlementTests|FullyQualifiedName~CombatAutoSettlementTests|FullyQualifiedName~CombatPetSettlementTests|FullyQualifiedName~CombatSmnPetSettlementTests|FullyQualifiedName~CombatTimedSummonBridgeTests|FullyQualifiedName~CombatJobModelBridgeTests.Barrage|FullyQualifiedName~CombatJobModelBridgeTests.Dream|Name~UnselectedBarrageDoesNotResolveAmbiguousLegacyStatuses|Name~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|Name=EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|Name=UnreadyOutOfOrderSummonerPressIsDeclinedWithoutLatchingPlayerModelFailure|Name~P1AcceptedNativeSelfAreaInput|Name~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~SourceRecastMirrorTests|FullyQualifiedName~CombatJobStateProjectionTests|FullyQualifiedName~CombatBunshinSettlementTests
   ```

2. `healers1` passed 12 of 12, zero failures and zero skips, before shield-break assertions.

   ```text
   Name~ManualTraining90_WHM|Name~ManualTraining90_AST|Name~ManualTraining90_SCH|Name~ManualTraining90_SGE|Name~ManualEquipment90_WHM|Name~ManualEquipment90_AST|Name~ManualEquipment90_SCH|Name~ManualEquipment90_SGE|Name~ManualTraining100_WHM|Name~ManualTraining100_AST|Name~ManualTraining100_SCH|Name~ManualTraining100_SGE
   ```

3. `shield1` reproduced missing Addersting feedback in three of nine cases. `shield2` passed all three Sage self-shield cases after the changes. `shield3` passed the Lv.100 ally case and four healer recipient cases. Both reruns had zero failures and zero skips.

   `shield1`

   ```text
   Name~ManualTraining90_SGE|Name~ManualEquipment90_SGE|Name~ManualTraining100_SGE|Name~ManualTraining90_NIN|Name~ManualEquipment90_NIN|Name~ManualTraining100_NIN|Name~ManualTraining90_SCH|Name~ManualEquipment90_SCH|Name~ManualTraining100_SCH
   ```

   `shield2`

   ```text
   Name~ManualTraining90_SGE|Name~ManualEquipment90_SGE|Name~ManualTraining100_SGE
   ```

   `shield3`

   ```text
   Name~ManualSageRecoversOneAdderstingWhenAnAllyBarrierIsConfirmedBroken|Name~ManualHealerRestoresHealthToTheChosenPartyMember
   ```

4. `followups1` passed 77 of 77 with zero failures and zero skips after the Lv.100 Sage change. This run covers the 69 training cases, two shield feedback tests, one natural Wildfire detonation, one ally shield case and four recipient healing cases. No new freeze, installation, multiplayer measurement or duty clear was performed.

   ```text
   FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~CombatSourceShieldFeedbackTests|Name=MachinistWildfireDetonatesOnceAfterTheOriginalTenSecondWindow|Name=ManualSageRecoversOneAdderstingWhenAnAllyBarrierIsConfirmedBroken|Name~ManualHealerRestoresHealthToTheChosenPartyMember
   ```

### Source lineage and scope

The source baseline was `F:/MoniqiBuilds/FruEnrageMechanicsAndDsrP7Survival20261215-v0813` (3,106 matching files, manifest SHA-256 `078B34AE0B953FF580EF60FD8531AC6FC085898245BB07613D30DDE794C6D946`). Antigravity stopped with errors. That snapshot had five core failures and was never installed in this review. The earlier `DsrP6ToP7ContinuousSurvival20261214-v0813` is [DEPRECATED] as a deployment source. All later numbers below identify independent freezes. This review used the installed 11/25 CN framework `15.0.4.2` and the local console updater. No external release was made. The cached plugin manager label is unreliable after a hot reload. Compare the running build ID, runtime ID and all installed DLL hashes with `Builds/FieldReview-20261215/live*/` before attributing a pull to a candidate.

### Modification summary

- **Shared runtime and evidence**. Made stationary ranged movement an explicit encounter choice and corrected short recovery rechecks. The review runner selects a reproducible party by seed, validates the roster generation and restores the saved party after exiting. The continuous auditor and FRU comparison read consecutive size-rotated diagnostic archives, preserving per-file SHA-256 values. Roster restoration logs are separated from the pull. The initial 0.8.15 DSR A capture included a separate restoration archive and remains historical diagnostic evidence. `py -3 -m unittest discover -s Tools/encounter-validation -p test_continuous_pull.py` passed all 13 tests.
- **FRU**. Preserved the targetable-window schedule. Removed borrowed burst anchors for replacement jobs. Added ice actor names from CN data (13555, 13556, 9358), frozen untargetable Shiva, Gaia staging and the time-stop presentation. Reuse the transition actors going into Oracle. The visual timing is inferred from local data and dialogue and still needs original footage comparison. Hold moving Dragoon dives during the storm. Advance the opening Blackest Night, add a Scholar fallback and prepare Swiftcast before Medica III. Allow a low-health returning physical ranged player to use Second Wind before the Oracle water stacks. [REMOVED] The provisional 0.8.15 Manaward conflicted with the Scholar barrier.
- **DSR**. Assign opening defensive cooldowns and P6 plume mitigation to the actual tank seats. Cover physical tank hits in P7, protect nonstandard swap receivers and reserve Dark Knight MP before planned shields. Use the P7 hit timeline to limit duplicate healing and spend Thin Air before exhausting White Mage MP. Changes preserve the original enrage times and boss HP.

### Field protocol and historical diagnosis

Each pull used local 1x combat with invincibility off, a level-synced AI-controlled Dragoon and seven NPCs. Full runs used ordinary entry. Phase starts were separate diagnostic runs. The seeded rosters, raw samples, exit snapshots, recovery receipts and hashes are under `Builds/FieldReview-20261215/live*/`. Job IDs are in seat order.

| Duty | Group | Seed | Jobs |
| --- | --- | ---: | --- |
| DSR | A | 81724691 | 19, 32, 24, 28, 22, 39, 23, 25 |
| DSR | B | 81908431 | 32, 21, 24, 28, 22, 39, 23, 35 |
| FRU | A | 92008128 | 32, 19, 24, 28, 41, 22, 38, 25 |
| FRU | C | 1055334 | 32, 19, 24, 28, 30, 22, 31, 25 |

- **0.8.14**. DSR A and B lost the off-tank at about 44 s. DSR A direct P6 lost the Dark Knight to a plume and direct P7 to the fifth Akh Morn hit. FRU A lost the Black Mage to the opening raidwide. Direct ice showed the named crystals, Shiva, Gaia and the time-stop effect, then the Dragoon dived into a storm. The party defeated Pandora on direct entry at 271.31 s with eight survivors.
- **0.8.15**. DSR A reached the late P5 swap before the Dark Knight died. B lost the Warrior on the third P2 cleave. Direct P6 A killed both dragons and reached P7. The timed diagnostic stopped during P7. Direct P7 A reached the final execution sequence with 1.94% boss HP left. FRU A direct ice survived the storm. Full FRU A reached the Oracle water stacks before losing the Dancer at 129.7 s. C lost the Ninja to the P1 raidwide before the delayed heal landed.
- **0.8.16**. DSR A lost the Dark Knight to the P2 split sword sequence at 245.8 s elapsed. FRU A survived the Oracle water stacks with 97,135 HP remaining on the Dancer at 131.3 s.
- **0.8.16 continued**. FRU A lost to Pandora enrage with 396,504 / 48,541,857 HP remaining (0.82%). Presence of Mind and Serpent’s Ire carried long cooldowns into P5. C killed Pandora with all eight alive at 06:25:23 JST. Row 3560 ran with decoded video and audio from 06:25:40 to 06:26:41. The runner ended the session after timeout. `natural_return` alone failed among the 14 automated checks. DSR B lost three to the P1 split attack when Temperance missed its weave. DSR A direct P7 reached execution, ending with 110,497 HP remaining (0.91%).
- **0.8.17**. DSR A passed P2 after reserving Dark Knight MP and covering the split swords. Confirmed 69,011 player HP after initializing from the confirmed roster. P5’s second Heel killed the Paladin for 105,928 at 823.15 s. A direct P7 ended at 58,063 / 12,178,508 HP (0.48%), with 219,667 at the first execution. FRU A lost the Dragoon to the 罪炎 stack at 74.74 s elapsed. Summon Eos was interrupted with 0.513 s left on the countdown cast. The same cancellation occurred in 0.8.14 A and 0.8.15 C. This pull did not exercise the new P4 end-of-phase cooldown reservation and P5 Assize recovery.
- **0.8.18 candidate changes**. Start the recorded Eos cast after initial movement and allow an ordinary retry when the pet is absent. Give Temperance an earlier weave, cover the outgoing P5 tank before the second Heel, and use the next P7 impact to schedule nonurgent healing outside multi-hit windows. A local controller-owned full-duty victory can return through the normal leave path after presentation finishes and eight idle seconds. The field runner waits for restoration and allows 120 s for completion.
- **0.8.18 live**. FRU A survived P1, P2, ice, Oracle and both originals. In continuous ice the three nameplates, the frozen Shiva, Gaia dialogue and scene filter were visible. The camera did not capture Gaia’s body in that pass. Direct ice on 0.8.14 did. This is a local time-magic presentation, with no change to combat speed. All eight reached Paradise Lost. Last eight-alive sample 706,737 HP (1.46%). Final hit accounting left 671,235 HP (1.38%) after the 1,090,421 melee LB. The slower original had 20.04% HP at 144.06 s. Serpent’s Ire and Presence of Mind fired in P4, delaying their P5 uses to approximately 25 s and 30 s. The third Presence landed too late for Glare IV. No P5 acceptance for this run.
- **0.8.18 DSR**. A survived P1 through P4.5. At 817.0 s (P5 at 144.57 s), Ancient Quaga killed Dragoon, White Mage and Black Mage. Dragoon remained at 35,543 HP for approximately 14 s before taking 43,164. Rapture started 0.45 s before damage and had not resolved. The second Heel remained untested. Direct P7 A entered execution with 238,684 HP on the last eight-survivor sample. Final damage left 25,507 / 12,178,508 (0.21%).
- **0.8.18 FRU A direct comparison**. All eight defeated Pandora (271.9 s phase clock). At 270 s direct entry had 0.18% remaining versus 1.46% continuous. The direct pull produced three Serpent’s Ire, seven Reawaken and nine Glare IV casts versus two, six and six. This isolates a real entry-dependent difference for this roster. The direct start does not qualify as continuous completion.
- **0.8.19**. Offline only. Added an optional closer exaflare route for the owned level 90 final plan, preserving the original fallback, RNG and ice routing. Tested the three observed sequences and their mirrored cases. No 0.8.19 field result is claimed.
- **0.8.20 changes**. Includes the 0.8.19 route. DSR can use one early Medica II after the P5 meteors if at least two members in reach have less than 70% effective HP and the cast can finish safely. FRU evaluates the combined remaining HP and the slower original during the P4 closing window to preserve cooldowns into Pandora. The measured late enrage override remains in force.

- **0.8.20 field**. Verified the loaded build `c9d31fc3-df27-45d6-b354-4a539a9dbfc5` against all nine installed DLLs. Direct P7 A finished at 217.6 s with eight survivors. The first stops for each exaflare were approximately 10.4 yalms from center. At 210 s the boss had 3.45% left versus 5.89% on 0.8.18. Direct entry required runner exit. Continuous DSR A lost the Paladin to Grinnaux’s 25,007 auto at 125.00 s elapsed. It had 24,147 HP before impact. The last Rampart opportunity expired at 95.022 s, immediately before Reprisal. Continuous FRU A reached Fatebreaker enrage without a prior death. Last sample 421,725 HP at 160.85 s. At the last alive sample Dragoon had dealt 3.223 M versus 3.662 M in the longer 0.8.18 phase. These runs did not exercise the new P5 recovery or P4 cooldown budget.
- **0.8.20 DSR B**. All eight passed the P5 meteors, Ancient Quaga, second Heel and P6. First death at 1,287.59 s (P7 196.6 s). Dark Knight took a 27,060 Akh Morn hit after falling to 2,982 HP. Both invulnerabilities were spent at 08:32:54 during P6. Only Holmgang was available at the final tower. Benison, Protraction and two Adloquiums still went to the protected Warrior. At 180 s the boss had 22.45% HP. This pull establishes a survival failure and does not establish the enrage result.
- **0.8.20 FRU C**. All eight cleared Pandora at about 270 s (08:57:13 JST), completed the ending movie and returned naturally. Restoration was confirmed. Automatic checks passed 13/14. One `entering` state interrupted 492 `running` samples at 08:51:33.2056033 (803.8648 s, Both 180.99463 s). The runtime ID and duty were unchanged and the clock never reversed. This occurred after fusion started, about nine seconds before the arena effects. The native readiness predicate can return false during a stay. The exact failing input was not logged. Preserve the failed `continuous_run` check. The two bosses had 21.06% and 19.39% left at 144 s, outside the early carry threshold.
- **0.8.21**. Offline only. For a Paladin main tank the second P1 Rampart window now accounts for the opener's 90 s recovery. The off-tank plan is unchanged.
- **0.8.22**. Includes 0.8.21. Redirect the final Akh Morn support to the main tank when only the off-tank has invulnerability ready. A Warrior off-tank can use Nascent Flash in that case. Prioritize the exposed tank when the other tank's invulnerability will outlast the next cast. The local updater installed the frozen build on all ten paths. The game reported build `e18b7453-ab45-4453-91d8-fe4aed22f2d7` and runtime `82428239-09f5-4470-a8fa-6ed2c578ef55`.
- **0.8.22 DSR A**. Eight survived through P5. At 09:18:52.135 JST (898.467 s), the off-tank Dark Knight took 116,866 damage from the first Holy Wing plume at 98,277 HP. Rampart and Shadow Wall were spent on the previous Heel. At 09:18:48.053 it was moving at 33.49 yalms, with 5,200 MP, a ready GCD and available Oblation and Blackest Night. No weaponskill was in reach to create a weave. The main tank survived at 7,302 HP.
- **0.8.23 candidate**. Allow the assigned plume tank to defend after the preferred time with a ready GCD. Added Oblation for the Dark Knight off-tank. The first freeze `v0823cn` passed 121 bridge and 226 of 227 targeted tests. The fixture expected Oblation when the earlier Rampart was still available. It was never installed. The second freeze separates the ready and previously spent Rampart cases and retains both Blackest Night timings.
- **0.8.22 FRU A**. All eight survived to Paradise Lost at 09:38:23.289 JST. The last alive sample showed 328,138 HP. The damage ledger including the 1,090,421 limit break leaves 312,737 of 48,541,857 HP (0.64%). At 144.34 s of Both, the originals had 2,484,914 and 2,406,053 HP (40.94% combined). Serpent’s Ire was used at 09:32:11 and then at about 21 s and 143 s of Pandora. White Mage started 54 Glare III casts and landed 49. Two casts started during residual displayed motion, two crossed scheduled wing or line movements and one was too late to land. During the Ice intermission, the local client showed the frozen central Shiva, Gaia and her dialogue, labels above the crystal actors and on the enemy list, the delay line, tint and particles. This visual inspection does not establish frame-by-frame fidelity.
- **0.8.24 candidate**. Includes the corrected 0.8.23 defense. For managed level 90 Dragonsong combat, keep the MP for Blackest Night at the three final towers, based on the rolled cycle clock. Continue allowing free attacks. In FRU allow an early combined 42% HP budget at the end of Both while retaining the individual caps, narrowing deadline and observed damage fallback. For Pandora NPC Glare III and Broil IV, share the two wing departure clocks with navigation and require a stable displayed position after stopping. The ordinary interruption rules still apply.
- **0.8.22 DSR B**. At 09:54:09.368 JST (915.03 s), the Warrior off-tank had 83,770 of 98,427 HP before taking 102,661 from the first plume. Bloodwhetting was active. Rampart, Vengeance, Thrill of Battle and Bloodwhetting had been used for the P5 tank swap. At 09:54:06.114 the moving White Mage had a ready GCD, 6,525 MP, Benison and Aquaveil available. Neither scheduled defense was delivered. The Dark Knight main tank survived at 20,179 HP.
- **0.8.24 verification scope**. Offline bridge and targeted only. Superseded by 0.8.25 before the full suite or installation.
- **0.8.25**. Permit the assigned White Mage to use Benison and Aquaveil from the preferred plume times even between casts. Keep range and target checks. Allow Scholar to top up an exposed tank before leaving range for the first plume. Add Embolden and Arcane Circle to the level 90 managed final-phase party buff plan. The first freeze had one test expecting Aquaveil at 114.5 s when Benison was still eligible and had priority. The second freeze covers Benison at 114.5 s and Aquaveil at 118 s independently. The failed freeze was never installed.
- **0.8.25 field identity**. The console updater installed `f21eb06d-e762-4097-aa72-728b28005a48` in eleven locations. The running game reported the same build and runtime `bce11557-b9a5-4737-bb3d-7ab0d9b84170`. The first freeze and both offline intermediate versions were excluded.
- **0.8.25 DSR B**. P2 Heavenly Heel killed the Dark Knight for 113,536 at 10:15:14.354 JST. Glare III started at 10:15:10.740, 1.122 s into Heel. The Blackest Night and Protraction were applied before the 10:15:13.331 snapshot. Aquaveil was pressed at 10:15:13.079 but status 2708 landed 389 ms after the snapshot. Benison was pressed at 10:15:13.829. This was earlier in the duty than the plume failure. No plume or final tower result for this pull.
- **0.8.25 FRU A presentation**. Ordinary entry showed frozen Shiva, Gaia on the far side, dialogue, the three distinct overhead crystal names, enemy list labels and the blue time spell during the delay line. This is a client observation, with no claim of identical retail timing.
- **0.8.25 FRU A combat**. The originals had 36.17% combined HP at 144 s. All eight defeated Pandora by the 270.3 s sample (10:34:46 JST). Serpent’s Ire fired at about 0.3, 121.6 and 242.3 s. Seven Reawaken and nine Glare IV casts were recorded. Of 49 Glare III and 71 Broil IV starts, 48 and 70 landed respectively. The ending completed and the party returned naturally with its configuration restored. 13 of 14 automatic checks passed. One `entering` sample at 10:29:09.2901575 JST, 804.27985 s elapsed, interrupted 500 `running` samples. The runtime, duty and monotonically increasing clock were unchanged. As on 0.8.20 C, `continuous_run` remains failed.
- **0.8.26 candidate**. Advance the AI White Mage’s Aquaveil and Benison for managed P2 Heavenly Heel to the beginning of the cast and +0.7 s. Keep the previous P5, non-owned, other healer and off-tank timings. The test fixture checks the P2 plan and both fallback paths.
- **0.8.25 DSR A**. Pure of Heart hit at 10:47:22.047 JST. The Dragoon, Black Mage, Reaper and Bard had 44,762, 37,589, 45,053 and 44,342 HP before taking 46,733, 48,104, 48,652 and 47,135 damage. The Scholar was healing Haurchefant. White Mage began Glare III twice and later used Solace and Misery. On the successful 0.8.22 A pull, Medica II had started 9.15 s before the Pure of Heart snapshot.
- **0.8.26 field identity and B**. The installed twelve DLLs matched build `6ea62b63-6868-4ca0-8469-d2bf4a836350`, runtime `a358752e-cd57-461c-9bfb-6d172a5c6e41`. Eight survived Heel. At 11:01:36 JST the Bard and Red Mage were at 53,785/68,225 and 43,813/62,077 HP. After two Cure II casts and Rapture the Red Mage had 52,798 HP and died to 53,755 damage at 11:01:48.076. Neither of these two failed recoveries included Medica II.
- **0.8.27 candidate**. Allow an earlier use of the existing second Medica II reservation on the observed Pure of Heart cast. Require two reachable injured party members below 80% effective HP, time to finish, a stationary AI White Mage, and a current rescue recipient above the critical threshold. Confirmation consumes the same slot. Retain the original schedule otherwise.
- **0.8.26 DSR A**. Eight reached P5. At 11:16:16.156 JST, Ascalon’s Might required 29,629 damage against the off-tank Dark Knight’s own 24,569 Blackest Night (1178) plus 11,230 Divine Benison (1218). The resolver reported an unknown partial barrier order. The next two hits also failed to resolve. The run was stopped and restored. All eight being alive at this point cannot be counted as a pass.
- **0.8.27 field identity and B**. Thirteen local DLLs matched build `233d585f-df0a-438e-8fe1-0a4f39956090`, runtime `63179ef3-cd22-4acf-86cd-2ad890486674`. Glare III started 12 ms before the P2 Heel cast. Aquaveil expired in the queue. The Dark Knight survived at 1,331 HP and drew both healers. Bloodwhetting landed 84 ms after the first Might. Benison on the off-tank expired in the queue. The Warrior had 38,132 HP after Excogitation and died to 41,495 damage at 11:24:58.613, 38 ms before Physick landed.
- **0.8.28 candidate**. For managed P2 with a Warrior off-tank, schedule Bloodwhetting 1.2 s earlier during Strength. Give White Mage 2.6 s for the opening Aquaveil and until +9 s for the Warrior’s Benison. In level 90 numerical Dragonsong resolution only, exhaust the target’s own Blackest Night first when the only other shield is the reviewed Benison profile. Public CN export `BMZb7jkwzvyX6JAq-20/page-001.json.gz` events 738–741 and 791–794 (zero-based) show action 25541 on target 1305 consuming 24,707 of 1178, then 7,783 of 1218 and the remaining 5,322 of 1218 on the next hit. Unreviewed combinations still fail closed. Record native readiness loss once per episode during active owned local play, preserving the original state and audit checks.
- **0.8.27 DSR A**. Eight passed Pure of Heart. At 11:39:21.304 JST (830.18 s), the same Blackest Night and Benison ledger as on 0.8.26 blocked three consecutive Might hits of 26,666, 29,279 and 34,796. The party returned and the roster was restored.
- **0.8.28 field identity**. All fourteen installed DLLs matched the frozen package. The same local client loaded `e3001e02-4361-4ada-95ef-011560450bb0`, runtime `1dda4095-43d6-4456-a6b3-9efb0dcb1e66`. The first two runs repeated both DSR seeds from ordinary entry.
- **0.8.28 DSR B**. All eight survived P2 Heel and Might after Bloodwhetting, Aquaveil and Benison. Medica II started at 11:58:06.118 and resolved at 11:58:08.050 before Pure of Heart. Both plume assignments and the last Akh Morn’s Edge were safe. The Dark Knight used all three planned shields. With 137,669 HP left at 219.54 s, the first execution killed both healers and the main tank at 12:09:22.525. Five finished at 222.53 s and returned normally (12/13 checks). Chain Stratagem came at 68.4 and 203.5 s against Battle Litany at 52.6 and 172.6 s.
- **0.8.28 DSR A**. At 12:12:18.080 the two knights had 48,094 and 1 HP. Six more direct hits totalled 47,296 before the reset. The White Mage delivered one Assize versus three on 0.8.26 and 0.8.27. The first slot expired at 4.014 s after Presence of Mind. The third expired during successive heals after its last admission saw a ready GCD and 2.144 s left. This pull did not retest the P5 barrier combination.
- **0.8.29 candidate**. Extend the first Assize deadline to the start of Lucid Dreaming and the third to 95.8 s. Apply the existing last-GCD priority to all three reservations. On an owned level 90 P7 clock, allow a Scholar to use a ready Chain against the actual Dragon-king from 1.4 s before a planned burst through its first four seconds when scheduled group recovery is clear, all live allies exceed half health and there is room to weave or the GCD is ready. Preserve the P5 target and recovery gates. The first build attempt failed compilation before freezing. No installation came from that attempt.
- **0.8.28 FRU A and C**. Both ordinary runs finished with eight survivors at Pandora 270.1 and 270.0 s, played the ending, returned naturally and restored the roster. Both passed all 14 automated checks. Manual review remains open. Ice again showed the named crystals, frozen center actor, Gaia and the time-magic presentation. At 12:26:22.326 and 12:47:14.250 JST the active readiness diagnostic caught a brief native `load=2 step=1` during fusion, even though the standard samples did not. On both pulls the player stayed near (0,0) until the final placement at (0,14). The earlier 0.8.20 C and 0.8.25 A results remain 13/14.
- **0.8.30 candidate**. Fusion uses no attack effect to move the local player. Attract alone holds player input and clears navigation. Send a directional push for the locally controlled, unprotected automatic player, using the existing speed and limiting travel to 2.4 seconds. Preserve fallback positioning at 2.9 seconds for errors over 0.2 yalms and preserve the original paths for other players and NPCs. No readiness or evidence rule changed. 0.8.29 was tested offline only.
- **0.8.30 verification**. `v0830cn` failed the three additional cases because zoning in without preparing a run did not seat the player. `v0830cn2` prepared the run and passed two cases. The long cross-arena test expected at most 12 yalms after 0.6 s while the fake character's quadratic ease-out actually covered 13.385. `v0830cn3` asserts the intermediate position against that curve within 0.05 yalms, checks the final position and exercises fallback correction. Neither earlier freeze was installed.
- **0.8.30 field identity**. The local updater installed `v0830cn3` into 15 plugin locations, all with the frozen DLL hash. Runtime `b3c7f8f1-ca8f-4a6f-aa75-ed1d33d36077` reported build `8dbfaffa-53ae-4b5c-ab9d-304572dba9c5`.
- **0.8.30 DSR A and B**. In A the Dark Knight off-tank used Blackest Night at 13:31:51.919. Registration at 13:31:52.514 rejected 11,230 HP of existing Benison. The 101,947 Plume killed the off-tank at 13:31:54.666 with 98,277 HP before the hit. In B the main tank lost two Blackest Nights at 13:36:31.735 (22,818 existing Benison and Galvanize) and 13:36:51.186 (13,476 Benison). Heel killed the Dark Knight at 13:36:54.229 for 109,133. The earlier fix addressed consumption when Blackest Night arrived first. The reverse registration order was still rejected. Both pulls returned to the original formation.
- **0.8.30 FRU A**. Fatebreaker enraged at 13:40:21.946. Summed applied hits totalled 22,243,464 of 22,289,071, a 45,607 shortfall (0.205%). The last sampled boss HP preceded the final hits. At 13:40:04.122 the movement log interrupted Flare Star with 1.074 s remaining during the fire tower approach and knockback. Triplecast came after the interruption. On 0.8.28 A the same caster delivered the late Fire III and Despair by 160.3 s. On 0.8.30 A neither landed. The difference in Black Mage damage alone was 114,855. This comparison does not isolate all changes between builds.
- **0.8.31 candidate**. Allow the reviewed existing shield combinations when registering the target's own Blackest Night in managed level 90 Dragonsong. Require exact per-shield accounting, unique sources and the original level and ownership checks. Absorb 1178 before 1218, 1917 or 1918 and then 297. Local public exports include `2Z1pFWzmDcfwQ3LV-3` at 1189931, `t81byMvQwKdRkX3P-4` at 12666761 and `2RhT1P6F4qrXbNHJ-14` at 7826891 and 8442855. Prioritize the last P1 Assize within 4.2 s of expiry after A's missed reservation with a ready GCD and 3.908 s left. The first two windows are unchanged.

### Regression attribution and controls

The 958 C# files under `Native/Runtime/AnoMech/` matched between the `ZeroSetupRelease` and `ConsoleUiRedesign` manifests. Commit `d9e76946` changes console UI and documentation. Later snapshots include combat and encounter revisions, including party timing, player input, phase entry, positioning and action policy. Comparing successive manifests is useful for locating changes. It cannot identify a single causal commit. The exact-zero precondition for level 90 Blackest Night already existed in `298fa679`. The 2026-11-25 three-clear DSR reference roster did not contain a Dark Knight. The 0.8.18 direct and continuous Pandora observations used the same release and roster but reached the final phase with different available resources. No historical binary was installed for a rollback comparison.

### Additional field and regression evidence

- **0.8.30 FRU C**. From ordinary entry all eight defeated Pandora at 270.0 s at 14:00:01 JST. The ending played, the party returned naturally and entry settings and formation were restored. All 14 automatic checks passed. No active readiness loss was logged during fusion. This pull does not cover the earlier A failure.
- **0.8.31 field identity**. Verified 16 matching installed DLLs after the console update. The game loaded `efb131b4-1247-46d5-8a7b-76b70ddfd398` in runtime `b597533a-35a3-49de-a706-ddffc7fd2611`. `dsr-full-reference` uses the documented 2026-11-25 DSR composition (21, 19, 24, 28, 22, 34, 23, 25) and encounter seed 2026. The distinct roster selector 2411 reproduces those seats. This checks the old composition against the new build, without rolling back the client.
- **0.8.32 candidate**. The P1 tower helper exposes the remaining cast time of the active fire follow-up 40130. Only the automatic Black Mage NPC in this scenario uses it to constrain the next hardcast and plan an instant weave. The fire helper must be active and casting. Ending the cast, switching sequence or leaving clears the constraint. Neither the boss timeline nor the action potency changes.
- **0.8.31 DSR reference, P5**. At 14:19:27.242 the impact snapshot found meteor `4000FE2D` alive at 6,124 HP. It had gone from 24,341 HP at 14:19:19.682 to its next hit only at 14:19:26.127. Scholar killed `4000FE0B` at 14:19:24.511. White Mage and Black Mage lost 25859 and 3577 to that dead target at 14:19:24.841 and 14:19:24.967. Samurai and Bard finished the last meteor 438 ms after the snapshot. Effective meteor hits by seat before impact were 28,452 / 71,273 / 174,041 / 53,303 / 89,524 / 51,948 / 50,589 / 109,425, plus 300,905 from the Bard LB across three meteors. These sum to 929,460 of 935,584. All seven bots dealt damage. The player Dragoon never hit the last meteor. The hit trace cannot verify visible animation playback.
- **0.8.31 DSR A and B**. A cleared meteors but spent Hallowed Ground in P5 at 14:32:20.767, then received a cooldown rejection at 14:36:49.386. Cauterize killed the Paladin for 172,863 at P6 154.86 s. Living Dead worked for the other tank. B lost the Red Mage at (7.2, -2.8) after the first P1 Slash snapshot at 14:38:26.687. The character had 34,518 HP after Medica against 34,690 damage. Lilybell preceded Glare. Assize and Indomitability landed after death. Both runs used ordinary entry. The three .31 runs ended and the original formation was restored.
- **0.8.33 changes**. In the final five seconds of the P5 meteor check the caster and regen healer account for the physical ranged flank and nearby melee coverage. Keep the LB and ordinary delayed damage eligibility. No hits are reassigned after release. The console shows `推荐` and previews the selected composition with the existing seat and lock constraints. The older DSR samples cleared three times on November 25. They do not certify this package. FRU C completed on .28 and .30. [REMOVED] The post-clear 3560 player and its private audio path have been retired. Victory, death, completion and the normal controller-owned idle return remain. Independent stages retain their exit rules.
- **0.8.34 DSR changes**. In owned P5 continuing into P6, an automatic Paladin holding the boss with an automatic Dark Knight partner uses two ordinary swaps. Rampart starts early enough to recover for the second sequence. Save the major cooldowns for that sequence and both invulnerabilities for P6 even if the short cooldown is rejected. On P1 the second Assize can precede the first Slash when a living non-tank within 15 yalms is below 60% effective HP. Otherwise the original 45.4–48 s recovery window applies. No potency, HP or enrage adjustments.
- **0.8.34 FRU presentation**. The .30 C capture (`live0830/fru-full-c/decoded.log`) recorded the start of 40232 at 13:54:21.447, the early 20099 change at +13.178 s, map 0x2F at +29.016 s, recovery at +67.24 s and the pull at +67.46 s. The revised sequence starts tracks 4578, 4573 and 4561 together once the final actor exists. It keeps the two prior actors for the fusion and reuses the hidden, untargetable incoming actor at combat handoff. Restart cancels pending cues. The local `m0914/show/mon_sp001.tmb` has 1,950 frames at 30 Hz. The music cue at frame 1,320 (44 s) and arena change at frame 1,745 (58.17 s) are inferred from the available track and camera evidence. The exact BGM command and subtitle timing remain unconfirmed. Recovery and combat are scheduled at 67.24 and 67.44 s. Direct entry and peer synchronization use the shared 23.44 s music offset. Verify in the game on both entry paths.
- **0.8.34 party and names**. The console explains recommended AI jobs and the default formation. The same recommendation fills the first eligible eight-player run and the preview while honoring the player seat, locked seats, saved choices and explicit solo practice. Short job names replace the suffixed NPC names. Product branding is unchanged. While a local practice alias is applied, the nameplate omits the free company tag. No account data is changed.
- **0.8.34 meter and multiplayer**. The ACT practice overlay retains the pull clock and cumulative damage across phase changes. The encounter still reads a separate per-phase value for targeting. LB damage has its own row and counts once. A fresh run resets the totals. In combat rooms the peer uses its own seat for YOU and party identity, receives personal cues and reconstructs the host's ordered cast, target and effect events with local IDs. This works when the host has no overlay request. Each participant still needs a local ACT connection and the configured overlays. The host keeps control of the run.
- **0.8.34 countdown**. Accept the first valid scheduled pull time even if it becomes available after the first clock update. Keep that deadline stable across network jitter. On an opening countdown, play local UI cue 3 at 15, 10 and 5 through 1 seconds and cue 1 at the start. The last five seconds are enlarged. Avoid replaying missed ticks. Exact audio parity with the retail countdown is unverified.

### Verification scope and deployment (2026-12-15 JST)

The pre-freeze combined check passed 148 of 157. The nine failures were P4 direct-entry tests which counted the opening 15 seconds as combat. The corrected fixture waits for the pull and retained its mechanic assertions. The fixture rerun passed 11 of 11. An obsolete test import stopped `v0834cn` before freeze. Discard that intermediate output. The first freeze `v0834cn2` passed the shared core, bridge and targeted tests but failed one of 38 additional FRU checks. The Dragoon and Dancer fixture inherited a Machinist from the new defaults, so there was no Dancer to apply Closed Position. Explicitly selecting job 38 in this fixture restored the original partner, burst and Esprit assertions. Its isolated rerun passed. [DEPRECATED] Do not install `v0834cn2`. Only `v0834cn3` is the final 0.8.34 candidate.

`v0834cn3/console-check.log` records three offline formation previews and a peer meter replay from P4 to P5. The fixture reached 42,000 total damage including 7,000 LB, with 25,000 personal damage over 125 s for 200.00 DPS. `v0834cn3/replay.log` exercises the embedded cactbot extension with a stub overlay host, including identity, deduplication, pause, restart, delayed prior events and teardown. These do not establish live two-client operation or audible playback. The last verified installed version remains 0.8.31.0. Desktop interaction was interrupted. No 0.8.32 or later package was installed or published in this review. Fresh full-duty evidence, visual and sound checks and a second live client are outstanding for 0.8.34.

The final `v0834cn3` freeze passed all five invocations with zero failures and zero skips. The five suites overlap. The 3,109 source entries differed from `v0834cn2` only in `FruNonDefaultJobsAndMechanicsRegressionTests.cs`. After verification, rechecked the source inventory, the outer archive, its console and nested plugin archive, both runtime DLLs and both test assemblies. [DEPRECATED] The 0.8.34 candidate is retained as the source comparison for 0.8.35 only.

### Eden center ice (2026-12-15 JST, 0.8.35)

The pre-edit inventory matched the final 0.8.34 freeze except for its post-test handoff. P2 previously retired the original and created a new 17823 with its default ice model 4374. The original now passes to the ice sequence and then the Oracle dialogue. It stops following, loses its target and leaves the enemy list. The Veil alone owns the center damage target. Light Rampant avoids reapplying the same transformation twice. Direct ice and Oracle entries start in light model 4375, model state 4, with status 2273 parameter 546. Only the ice entry freezes the actor.

[REMOVED] The 19 s crystal spawn no longer swaps slots 24 and 25. Frost at 2.31 s shows both. The local CN scene places `sgvf_n4gw_b3561` at the center and `sgbg_n4gw_a3_ice01` two units south. Both hide tracks for the latter end hidden. The candidate breaks slot 25 once at 1,256,902 cumulative accepted damage while the Veil is alive. This matches the existing Icecrusher amount for 2,513,805 maximum HP. Slot 24 and status 1150 stay until the Veil falls. A killing hit skips a redundant intermediate change. Restart cancels pending work. Direct Oracle does not send an ice break. No changes to the combat clock, job policies or HP contract.

`v0835cn/party-ice.csv` covers 12 earlier local runs with a logged Veil spawn and Gaia cast. In 11, logged party damage reached 1,256,902 before the nominal cast plus 2 s impact. In `live0828/fru-full-a`, the party had dealt 1,126,657 at that point. Waiting for a surviving target after Gaia's hit would usually omit the partial break. The half-damage trigger and the choice of visible layers remain an inference. These logs cannot establish retail timing, geometry or the amount of ice visible on screen.

The focused pre-freeze run passed 9 of 9. The tests use protected seats with controlled damage to distinguish actor continuity, both damage orders, an early kill, a lost dark crystal, a restart during the swing, and direct Oracle entry. The initial restart fixture used a 20 s limit for a 33.6 s Oracle preparation and the initial boundary check sampled before queued damage delivery. The corrected tests use the explicit preparation duration and process one frame per hit.

`v0835cn/console-check.log` and `v0835cn/replay.log` record offline formation previews, peer ACT totals through P4 to P5, and the cactbot replay using the script extracted from the packaged console. The installed plugin inventory still contained 16 copies matching the frozen 0.8.31 DLL. Desktop control was stopped earlier. No 0.8.35 install or publication occurred. Visual review, live multiplayer, audible cues and ordinary full runs remain outstanding.

All five 0.8.35 invocations passed without failures or skips. Build `0e3fb5a0-7054-44e2-8642-aeb645b939b4` is retained as the previous ice presentation checkpoint.

### Multiplayer lobby and personal AI (2026-12-15 JST, 0.8.36)

The host can select a listed duty or phase before starting. The lobby publishes that choice immediately and resets stale phase settings. Switching to Eden clears temporary job choices. Members follow the host's selection. Every participant can opt in to AI for their own seat before the start check. The choice defaults to off, survives a retry in the same room and clears on exit. Manual participants keep movement and combat input. Dragonsong mechanics practice only delegates movement.

Combat uses the host's local player path for a consenting host. A delegated guest keeps their name, role and job on the host simulation. The guest follows positions for the active pull, receives their own contribution to the meter and suppresses duplicate upstream inputs. Use the same build on every client. No duty scripts or job rules changed from the 0.8.35 freeze.

The focused pre-freeze run passed 15/15 with zero failures or skips using `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~ProjectRoomDutyTests`. Simulated lobbies covered a Dragonsong P5 to Eden change, agreement on guest damage, start restrictions, and mixed manual and delegated seats in both Dragonsong modes. These short tests use protected seats. `v0836cn/console-check.log` records the offline host and guest control checks, formation previews and synthetic peer ACT totals across P4 and P5. `v0836cn/replay.log` covers the embedded cactbot replay.

Frozen results were `fusion` 174/174, `bridge` 127/127, `targeted` 527/527, `results-core` 552/552, `fru` 42/42. All had zero failures and skips. Filters overlap. The Windows archive, its console and nested plugin, relay, frozen test hosts and source manifest matched the recorded hashes. The handoff update follows the freeze and is outside its coverage.

Build `dc233f50-b815-4c24-b798-5df0edca89da` remains the local 0.8.36 lobby and personal AI checkpoint.

### Manual combat and striking dummies (2026-12-15 JST, 0.8.37)

**Observed on installed 0.8.31.0**. Five local single-dummy starts between 19:42:55 and 19:46:56 showed manual input from SGE, GNB, DRK, PLD and NIN, no active numerical engine and no combat settlements. The Dragonsong P1 host session showed both declined requests and successful SGE actions, including Dosis III for 10,115 at 19:42:03, periodic damage and area damage. The log also flagged effects for upgraded actions. A host warning alone does not establish a failed damage event. The trace did not establish the outcome of manual AST casts in the field.

**Changes from 0.8.36**. Default Lv.100 dummy practice binds the i735 player model or dragoon kit without Eden NPC decisions or HP sync. Selected profiles bind the client model and its numerical support path. A stationary dummy run used to complete when scheduled events ran out, stopping the model clock. Owned practice now remains running, checks readiness on start and retry, uses adjusted actions where appropriate and retains settlements. Unowned scenarios keep their previous completion behavior. The Lv.90 path covers direct and periodic healing, defenses, barriers and self-centered attacks. Room simulation resolves self-centered attacks at the guest and applies the support profiles. Effect playback also recognizes registered job actions with a game action row. Unknown IDs remain rejected.

**Focused checks**. The last combined pre-freeze invocation passed 34/34 with zero failures and skips using `FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SelectedGuestInstantAttackDamagesHostTarget|FullyQualifiedName~SelectedHealerGuestRestoresHostHealth|FullyQualifiedName~UpgradedPlayerEffectsAreRegistered`. The two earlier 26-case runs covered overlapping subsets. Simulated clients checked HP changes, action effects and defensive statuses in both level brackets, Lv.100 combos and restart, and guest attacks and healing on a Dragonsong host. The selected Lv.90 fixture substitutes the native profile and gauge binding. These tests do not cover every skill or the live native input path. `v0837cn/console-check.log` and `v0837cn/replay.log` record offline checks of the console, room controls, peer ACT totals and embedded cactbot script.

**Frozen checks**. `fusion` 206/206, `bridge` 127/127, `targeted` 559/559, `results-core` 552/552, `fru` 42/42. All five invocations had zero failures and skips. Filters overlap. The archive, nested plugin, relay, console, test assemblies and manifest matched the recorded hashes. The subsequent handoff update is outside the freeze.

[DEPRECATED] Both clients subsequently ran 0.8.37.0. The following checkpoint supersedes its installation instructions.

### Multiplayer combat and job assignments (2026-12-15 JST, 0.8.39)

**Failure isolation**. The two 0.8.37 Eden starts were declined because the Scholar was level 90. Dragonsong started with both clients under AI control. The host Ninja issued 28 inputs over 28 seconds. Both knights took damage from the Scholar's area attacks, but the room missed the shield opener. The recorder also failed to forward native effect ownership. The Paladin used Hallowed Ground, received no status 82 and died to Holy Shield Bash. The uninstalled 0.8.38 diagnostic separately reproduced zero inputs on Eden's swapped NIN/RPR and PLD/DRK pairs. The roster allowed the swaps while the rotation required the original job at each seat.

**Changes**. Route Eden preparation and combat by actual job while keeping physical assignments for mechanics. Forward effect ownership and vital writes through the recording transport. Enable the selected Dragonsong P1 preparation path for assisted shield healers in host rooms. Respect manual seats, require real shields, avoid redundant emergency casts after confirmed Benediction and allow the shifted second and third Energy Drain windows. Report room start failures to both clients. No potency or permanent account changes.

**Diagnostics**. `Builds/FieldReview-20261215/v0839cn/matrix.log` records non-auto damage for all 21 level 90 policies in a 30-second model probe with instant input confirmation. Twenty level 100 jobs and four additional swaps exercised the simulated Eden opening with all eight seats dealing non-auto damage. Dragoon uses its own kit and separate core tests. The swapped Ninja and Paladin issued 31 and 22 inputs respectively. Console preview and offline embedded cactbot replay passed. These checks do not measure sustained damage or native input latency.

**Two live clients**. Both loaded build `78ed55d6-a722-411c-9789-2785f698464a`. The 22:42 Dragonsong P1 pull recorded eight 19,566 barriers before combat, three Energy Drains, healing and mitigation, status 82 and 98,277/98,277 HP after Holy Shield Bash. Every seat dealt damage. The host Ninja used at least 50 inputs before dying to the second Shining Blade. At 63.8 seconds the other seven had reached (5,0) while the host was at (1.7,-0.6). Some frames exceeded 0.28 seconds. No full clear, live level 100 party, enrage margin or live ACT/cactbot result is claimed. The handoff entry is outside the source freeze.

### Continuous starts, local input and peer job decisions (2026-12-15 JST, 0.8.40)

**Changes**. Catch up the manual action clock on input, publish the level 90 Dragoon combo on confirmation, suppress stale queued input numbers and protect a delegated player's manual command. Apply the three measured Dragonsong prison hits (25313, 25369, 25316), start the second Shining Blade route earlier, interpolate ordinary assisted movement and remove the countdown panel background. The console and loaded plugin matched the frozen build. The installed legacy directory label does not identify the loaded assembly.

**Room scope**. Assisted guests compute available job buttons from their private simulation stream. The host validates the current resources, filters combat queries and still runs authoritative job clocks and effects. Idle manual clocks combine safe intervals until the next event or input. The eight-seat simulation coalesced 148 advances and recorded positive damage from seven guests. Console room preview and local ACT and cactbot replay passed. This is not an eight-PC frame-time result.

**Field evidence**. `Builds/FieldReview-20261215/v0840cn/` contains the native countdown image and two ordinary seed 4025 starts. Dragonsong cleared the second Shining Blade but three players died to separate Heavensflame hits at 104.469 s. The Sage spent healing resources early and missed both Kerachole slots. Eden reached Absolute Zero with no prior deaths. Its last living sample was 5,076,024 HP, 45,778 above the allowed 5,030,246. The enrage wiped all eight at 364.053 s. Both sessions returned and restored the formation. Neither run met continuous acceptance. No release approval is implied. This entry is outside the frozen source inventory.

### Continuous duty and peer rehearsal (2026-12-16 JST, 0.8.41)

The local console and five plugin copies matched the frozen build. The loaded instance was `f235d1b7-0896-4a5b-b532-cc07eb4b129e` on process 18864. Verification evidence is under `Builds/FieldReview-20261215/v0841cn/`. This checkpoint supersedes 0.8.40 for local rehearsal only.

- Eden checks the Usurper body below 20% to reserve fresh offensive cooldowns, drugs and offensive LB until the crystal phase. Basic attacks, committed sequences and defensive actions remain available. The controlled dragoon prioritizes GCDs and movement recovery. Dragonsong reserves sage resources for the Skyblind sequence and protects the scholar cast before grouping. Job lookup indexes and restricted priority lists reduce repeated queries.
- Peer clients replay private ordered job inputs locally for gauges, cooldowns and assist choices. Host validation, shared state and authoritative settlement remain. Room aliases, ready locks, local clocks, restart seating and rejected inputs were revised. In-game room panels were removed. Console preview and peer replay covered recommended composition, duty switching, assist selection and local ACT continuity across P4/P5. Eight physical clients remain unverified.
- `fru-full-a` (4025) finished from P1 at 1153.2932s with zero deaths or recorded faults and all 14 automated checks passing. Return and settings restoration passed. Body HP went from 5190015 to 4745715 of 25151231 and finished at 4568671. This was a short hold. MCH 24505800, DRG 23192428 and NIN 23114875. The desired top two melee ranks were not demonstrated. Sampled advancing frames had a median of 35.3 per second and p95 of per-second worst frames of 88 ms during concurrent regression. Manual audiovisual and performance review remains open, so the run is not release acceptance.
- `dsr-full-a` (4025) stopped at 101.058075s. A 1855 hit met Holos 3365 and Divine Benison 1218 with no reviewed partial absorption order. `dsr-full-reference` (2411) survived the earlier wing failure, then lost six party members to Pure of Heart at 172.84616s. Neither qualifies for release. Further field evidence belongs to its own candidate.

### Continuous duty and peer rehearsal (2026-12-16 JST, 0.8.42)

The console and all six local installation copies matched the frozen package. The running plugin reported build `8e00cdc4-4f19-47a5-8037-bb4dd86757e9` and instance `47bf042a-8f39-49c8-b342-ec6710917bcb` on process 18864. Evidence is in `Builds/FieldReview-20261215/v0842cn/`. This is a local rehearsal, with no external publication.

- **Additional 0.8.41 field evidence**. `v0841cn/fru-full-reference` (2411, DRK PLD WHM SCH SAM DRG BRD BLM) reached the crystal phase after crossing 20% on the Usurper and reached Pandora without a death. Paradise Lost killed all eight at 1141.0721s. The last pre-enrage snapshot at 1140.2347s had 589191 of 48541857 HP. The final damage tally left 542187 HP (1.117%). DRG used two Litany windows. BRD delayed its first P5 Battle Voice and Radiant Finale about 96s and 107s beyond readiness. The LB3 already landed. This failure belongs to the previous build.
- **Shared combat**. The selected level 90 Dragonsong contract consumes Divine Benison before Holosakos for the exact two layers. Public export `xVPK8gR21qap63Ff-6`, target 8 at 1436956 and 1438780, establishes relative order with Eukrasian Prognosis present. The clock for Eden auto-attacks starts monotonically after preparation. The auto-numeric and numeric-timing suites passed 47 and 12 cases respectively. The short MCH replay removed two backfilled autos and does not explain the entire damage ranking.
- **Duty plans**. Eden dragoon retains Life Surge across the fire tower knockback and prioritizes finisher resources when P1 is about to end. Dragonsong prison recovery uses remaining cast time for mitigation and healing. `dsr-full-a` (4025) passed the previous 101s blocker and stopped at 138.99599s on a 17880 incoming hit against Brutal Shell 3727 and Shake It Off 14741. No death preceded the stop. The ordering for this pair requires a separate change.
- **Multiplayer**. The eight-seat simulation covered three assisted and four manual peers plus host, private inputs, local job state, countdown, ACT and markers. Console preview and replay covered duty control, assistance selection and cross-phase local ACT/cactbot events. Physical multi-PC latency, packet loss and presentation parity remain open.
- **Dragonsong reference pull in progress at handoff**. `v0842cn/dsr-full-reference` (2411, WAR PLD WHM SCH DRG SAM BRD BLM) survived the earlier prison failure and cleared both dragons. At 1093.348s all eight were alive in the final phase. All four meteor targets went from 116948 HP to zero between 02:50:17.275 and 02:50:29.088 JST, with 50 positive applied deltas totalling 467792. In roster order the hit counts were 1, 13, 8, 4, 3, 10, 8 and 3. The final outcome requires separate confirmation.

### Continuous duty and peer rehearsal (2026-12-16 JST, 0.8.43)

The local evidence directory is `Builds/FieldReview-20261215/v0843cn/`. This candidate has no external publication or 1.0 acceptance.

- **Previous Dragonsong result**. The 0.8.42 reference pull (2411) finished the duty and returned with entry settings restored, no boundary issue and no settlement fault. The first Morn Afah tower killed the shield healer, regen healer and off-tank at 02:58:52.020–.038 JST. The lethal hit on the boss landed at 02:58:52.317. Three filled execution towers sacrifice their occupants by design. Twelve of thirteen automatic requirements passed. Full survival and presentation remain open. Measured from the main log, active job-engine windows had a median of 39 frames/s and a 95th percentile worst frame of 135 ms under concurrent verification load.
- **Shared combat**. The selected Dragonsong 90 contract permits Brutal Shell (1898) on the caster and Shake It Off (1457) in either order. Consume Brutal Shell first and carry remaining Shake It Off across receipts. `KhP3V2qRFDYfHZN8-4` at 686732 and `cXFZCvJL3j8KYM4n-33` at 55210390 show relative order in observed stacks. A 17880 hit into 3727 plus 14741 leaves 588. Other combinations retain their prior gates.
- **Eden**. Use joint health, time and survival to decide whether BRD, WHM and DRG can carry burst to Pandora. Release the hold on insufficient margin. Anchor the final burst windows to scheduled Chain Stratagem when a scholar occupies the shield seat. Respect native cooldowns and healing priority. DRG uses recast-bound retries, a melee opener when already closing, and a final Wyrmwind check against release time. No HP, potency or enrage change.
- **Local performance**. Cache static action descriptions per eligible job session. Compare all 21 jobs at levels 90 and 100 with repeated advances and DRG opener. The 630 queries and 32040 rows produced the same SHA-256 `FD5AD422AE5E89B7AE661F6DBFF4F7EDF33EF9017E5949CFFD578131A31C158C`. Auto-numeric passed 47 and numeric-timing passed 12. In an alternating embedded engine microbenchmark after one warmup batch per version, four batches of 112 full queries for the eight level 90 jobs took median 1163.5 ms (0.8.42) and 648.5 ms (0.8.43). These are local full-catalog timings, with no direct FPS or network interpretation.
- **Multiplayer**. Reuse encoded seat input, validate reply age against transmission time and invalidate stale answers on replay or disconnect. Separate host and peer priority caches. Host still advances authoritative job state, validates actions and settles shared effects. Console preview and timeline replay covered duty selection, guest assistance, start lock, local ACT through P4/P5 and cactbot markers. Eight independent physical machines remain unverified.
- **Verification history**. The first expanded target run passed 437 of 439, with two preparation assertions using a superseded roster or including the opening countdown in the combat clock. Corrected the tests against the recommended formation and actual combat start, retaining the damage and survival checks. Preserved the original evidence under `initial-targeted`, `initial-bridge` and `initial-verification`. Re-froze only the two test sources and the runtime test assembly, checked all remaining source and distribution identities, and repeated verification.
- **Installed and exercised on December 16**. Bound plugin build `459e28b2-8006-4dfe-92c1-6dcd57ecb61f` (revision `639329542739856816`) on the local client. Rechecked the frozen contents after the successful verification. Eden 2411 from pull at 1x without invincibility crossed from 20.36% to 19.17% in P2 and killed the ice 1.981 s before the cast completed. All eight survived to Pandora enrage at 1142.22 s, 10/14 checks. At 03:48:37.742 following Caustic Bite, a missing over-time potency in the bard engine halted further bard damage at 15,171,321. This run failed. Dragonsong 4025 began on the same build and is pending review. No release acceptance.

### Continuous duty and peer rehearsal (2026-12-16 JST, 0.8.44)

The local evidence directory is `Builds/FieldReview-20261215/v0844cn/`. Only the matching console and plugin form this candidate. No external release or 1.0 sign-off.

#### Previous field observations (0.8.43)

- Dragonsong 2411 cleared from P1 on the installed client at 1x with invincibility off. All 13 automatic checks passed, including eight living seats throughout, natural return, restored settings, no settlement fault and no arena violation. The last active snapshot was 1312.5829 s. P5 meteor hits by seat were 6, 13, 12, 6, 8, 12, 8 and 4. The final hit preceded the first execution tower by 1.602 s. BLM dealt 10,069,157, SAM 9,078,832 and DRG 8,789,367. Across 1309 active frame windows, median FPS was 48.5 and the 95th percentile of window maxima was 98 ms. These observations establish neither stable margin nor frame-time acceptance. The support audit identified 11 expired owner-bound P1 requests including conditional recovery and earlier casts. Review actual damage coverage separately.
- Dragonsong 4025 reached P2 with all seats alive and timed out at 191.5618 s. Three stacks of Mana Stack replaced the RDM opener. Verholy was used after the timeout. The new handoff allows a healer to precast only when the three-stack finisher is genuinely ready. Keep the original countdown and finisher.
- Eden 2411 crossed the P2 gate at 19.17% after 20.36%. Previously committed damage continued to 18.11%. DRG used Wyrmwind Thrust, Battle Litany and High Jump in the ice phase. The last ice hit landed 1.981 s before cast end. Eight seats reached the last phase. Pandora had 3,918,960 HP left at enrage. A Bard periodic effect exception at 03:48:37.742 JST stopped further Bard damage and subsequent Troubadour. Ten of 14 checks passed. This is a failed run. The 0.8.41 reference group also fell short by 542,187 without this exception.

#### Candidate changes and focused evidence

- Preserve independent Bard effects from a shared refresh node when a single DoT is overwritten, expires or is mutually exclusive. The build adapter removes the matching effect and target only. Keep missing-potency diagnostics. No pinned upstream files, damage coefficients, boss HP or deadlines changed. `Tools/JobEngineBuild/tests/bard-periodic-refresh.cjs` passed four level/order cases. Periodic inputs passed 12 suites covering 56 vectors, auto-numeric 47, numeric timing 12 and Barrage 13.
- Dragonsong uses a DRG priority update around resource caps, jumps and final uptime. SAM uses an available instant action during unsafe casts while preserving Sen. Allow WHM Assize in the last execution window. Protect a final SCH stack for Ultimate End on a continuous pull and schedule earlier Soil for the first two P7 tower sets so the next field can cover Gigaflare.
- Eden adjusts NIN burst and movement timing, DRG ice and joint target selection, role debuffs before competing alternate casts, Swiftcast for four moving shield windows and the last Bell before a queued Glare. Begin the three fusion tracks together when the model is available. Retry at 50 ms intervals for up to 1 s, and skip a delayed start if the complete 65 s track would overlap combat. Keep arena, dialogue and music anchors.
- Reuse exact priority rows within the same revision and cooldown settings, with fresh admission. Cache static resource descriptors per engine session. Across 21 jobs at 90 and 100, 1680 advances produced 58880 resource rows with identical output SHA-256 `927D9351406E6EB3155421C84270786AE5900B819AEE2183CED898390E97E6A4`. The isolated embedded-engine benchmark of eight sessions and 400 advances per batch measured medians of 275 and 179 ms after two warmup pairs and five measured pairs. This is not a whole-game latency measurement.
- The console preview and replay covered host duty selection, guest opt-in, start lock, cross-phase ACT, LB, markers and cactbot cast names. Eight-seat tests exercise seven peer engines, mixed manual and automatic control and missing-batch recovery. The host still maintains authoritative numerical state and settles shared effects. Independent physical clients and in-game audiovisual review remain outstanding.

### Continuous duty and lobby validation (2026-12-16 JST, 0.8.45)

Local candidate in `Builds/FieldReview-20261215/v0845cn/`. Release approval remains open.

#### Previous field observations (0.8.44)

- Eden 2411 reached the last enrage with all eight alive, then wiped with 54,008 of 48,541,857 HP left. Eleven of 14 checks passed. No settlement or tick fault. Bard finished with 19,064,504 damage. BLM dealt 25,496,038, SAM 25,087,851 and DRG 22,524,753. Track LB separately at 2,183,543. P5 alone was BLM 8,308,772, SAM 7,770,695 and DRG 7,274,752. DRG had 18 observed intervals above 2.60 s. Across 1134 frame windows, median FPS was 54.2 and the 95th percentile of window maxima was 113 ms with other work running. Performance approval is open.
- P2 sampled 20.54%, 18.72%, then 17.86%. Final ice damage arrived 1.579 s before cast end. The in-game enemy list showed the ice and both crystal names. The transition showed dialogue, dark effects and the new arena. The Pandora slot 4561 progressed from 3.77 to 105.88 animation frames and remained selected after four seconds. Track 20099 started 44.097 s after fade initiation. Full audiovisual fidelity has not been established.
- Dragonsong 4025 used WAR/GNB/WHM/SGE/DRG/VPR/MCH/RDM. GNB used No Mercy and Bloodfest, missed Superbolide with a zero GCD remaining and died at 84.834 s to Execution for 137,224 versus maximum HP 98,277. Benediction was scheduled after damage. Nine of 13 checks passed. Settings were restored. This failure remains open for the next candidate.

#### Candidate changes and focused evidence

- Count Battle Litany once on the player regardless of source. Collect a single late-input observation per delayed Pandora GCD. Preserve the original lock and request rules. Advance P1 Sentinel and Rampart on the reference axe holder, adjust Plenary Indulgence and Fey Blessing around actual healing and pet readiness.
- Keep only verified same-build room aliases in the lobby. Tie readiness responses to an attempt and cancel on roster changes. The console labels seat, job, ownership, local member, AI, and connection status separately. A lost seat selection cannot submit a different seat. The host may reuse a covering priority batch at the same revision. Peer-side decisions still require host admission and settlement.
- Offline WPF checks passed for guest opt-in, aliases, seat conflicts, release, scenario changes, start locks and local mode. The embedded ACT and cactbot replay passed across a phase switch. Development multiplayer selection ran 666 cases successfully with 66 pre-existing ignored LinkInterruption cases outside the formal selection. These cases remain unverified. No eight-device test has been performed.

### Continuous duty and performance validation (2026-12-16 JST, 0.8.46)

Local candidate in `Builds/FieldReview-20261215/v0846cn/`. Release approval remains open.

#### Previous field observations (0.8.45)

- Eden 2411, DRK/PLD/WHM/SCH/SAM/DRG/BRD/BLM, cleared at 1,158.005 s with all eight alive throughout. Fourteen of fourteen automated checks passed. The last Usurper sample was 18.24%. The last ice and Pandora hits preceded the cast deadlines by 1.552 s and 1.099 s respectively. Total damage was BLM 25,484,292, SAM 25,411,152, DRG 23,911,437, BRD 18,903,473 and separate LB 1,556,448. In P5 the player used 106 weaponskills and 96 swings. Eighteen of twenty late GCD observations followed a swing by 405–438 ms. The median of 1,136 frame windows was 51.8 FPS with a 95th percentile window maximum of 62 ms during concurrent work. The enemy list showed named ice and crystals. Dialogue, flashback and arena changes were visible. Central actor, full audiovisual fidelity and frame performance still require review.
- Eden support review found the first P5 Akh Morn occurred before Soil applied and the second Polarizing return movement interrupted Concitation before the third hit. These are open on this candidate. An observed clear alone does not close support coverage.
- Dragonsong 2411, WAR/PLD/WHM/SCH/DRG/SAM/BRD/BLM, reached P7 with eight alive. P5 logged damage on all eight meteors from all eight seats (73 entries plus three LB entries). At 06:10:17.029 JST, t=1,185.13 s, incoming damage could not confirm the original recipient or shield state. The run paused at 6,089,789 HP. Ten of thirteen checks passed. Completion, natural return and clean settlement failed. The runner restored entry settings. Median FPS was 47.0 over 1,181 windows and P95 of the worst frame per window was 80 ms under concurrent load. This is an unresolved failure, not an enrage.

#### Candidate changes and focused evidence

- Prefer an imminent Pandora weaponskill to a due AI swing within 300 ms, keep the full weapon delay on actual application and constrain High Jump to a safe weave. Preserve admission and animation locks. Update Dragonsong P1 execution invulnerability, Benediction and Essential Dignity scheduling. Revise Eden movement-sensitive casts, dark knight MP reservations and Addle scheduling. Reuse repeated job state projections.
- All 47 new development checks passed. Offline console previews verified the lobby, ownership locks and party presets. ACT replay retained party and LB totals across P4 to P5. The embedded timeline passed peer cue, pause and stale pull checks. No physical eight-device field test or final audiovisual acceptance is recorded.

### 1.0 preparation and continuous field validation (2026-12-16 JST, 0.8.47)

Local candidate in `Builds/FieldReview-20261215/v0847cn/`. Release approval remains open.

#### Reproduced failures on 0.8.46

- Eden 2411 (DRK/PLD/WHM/SCH/SAM/DRG/BRD/BLM) reached Pandora enrage at 206,063 / 48,541,857 HP on the last pre-wipe sample. Eleven of fourteen automated checks passed. Usurper ended at 18.16%. The last party hit on ice preceded its cast end by 1.574 s with eight alive into P3. The Samurai began Tendo Setsugekka at 06:40:54.438, then LB at 06:40:56.296. The LB hit at 06:41:03.034, 0.576 s after the enrage cast end and before the first death at 06:41:03.312. First Soil arrived 176 ms after the Akh Morn cast began. All eight shields arrived 2.337–2.338 s after the third wave of the second Polarizing Strikes. P5 DRG used 109 weaponskills, 96 swings and eight High Jumps for 7,681,212 damage. Full run totals were BLM 25,626,101, SAM 25,177,019, DRG 24,127,722, BRD 18,667,179 and LB 1,195,133. Median FPS was 55.2 over 1,132 windows and P95 of the maximum frame time per window was 62 ms. Named ice and crystals, Gaia dialogue and timeline were visible. MopiMopi2 reported No Data despite a connected feed. Center actor and audio were unconfirmed.
- Dragonsong 4025 (WAR/GNB/WHM/SGE/DRG/VPR/MCH/RDM) survived Execution. At 06:44:30.540 and 06:44:30.547 Brightwing killed WHM and SGE with 57,383 and 58,018 damage. The second wave killed RDM and MCH. Feint came after the first pair died. Nine of thirteen automated checks passed. Median FPS was 45 over 157 windows and P95 of window maxima was 82 ms. Both runs had concurrent system load and restored entry settings.

#### Changes in the frozen candidate

- Eden schedules Samurai LB before a competing cast, advances Soil and Swiftcast for the movement window and revises specific P1 and P4 support timings. DRG yields an AI swing for an imminent weaponskill in sustained uptime, with exceptions for manual input, P2 conservation, ice, departure and final hits. No potency, HP or enrage adjustment.
- Dragonsong resolves the observed P7 three-shield partial absorption when both earlier barriers must be exhausted. Unknown ordering remains guarded. Pure of Heart checks actual HP, shields, range and time to bait for prison recovery. Advance Feint for GNB/SGE and propagate confirmed P1.5 Feint for both waves.
- Support per-seat AI changes during combat, manual priority, manual autoattacks before the first skill and explicit owned-seat range recognition independent of alias. Synchronize initial formation. Reuse encoded reliable messages, repeated job projections and validated remote candidate lookups including Lv.90 NIN. Host retains final admission, model advancement and settlement.
- ACT room events and party use synthetic seat identifiers and remove native player names. Preserve local mode, aliases, duplicate names, player attribution, LB and full-pull totals. Provide parseable empty maxima for MopiMopi2. Frozen console preview and event replays passed room toggles, identity, privacy, timeline and phase continuity. Multi-device play, live overlay rendering, sound and frame-time acceptance remain independent checks.

#### Field results and revised scope (2026-12-16 JST)

Four ordinary P1 pulls, 1x with invincibility off and settings restored. No tick or settlement fault was reported. These are observations for this freeze only.

| Duty / seed | Checks | Median FPS | Outcome |
| --- | ---: | ---: | --- |
| DSR 2411 | 13/13 | 49.5 | Eight survived 1315.661 s. All eight seats hit meteors. Final hit led enrage by 0.665 s. |
| FRU 2411 | 10/14 | 12.5 | P1 wipe at 177.433 s. Last sample had 30,450 HP remaining. |
| FRU 4025 | 11/14 | 12.8 | P2 ended at 18.16%. Ice cleared with 1.547 s left. P5 enrage at 1145.225 s with 1,046,085 HP after recorded damage. |
| DSR 4025 | 9/13 | 11.4 | WHM died to a 46,668 hit at 76.761 s in P1. |

The 4025 DSR roster included GNB and SGE as AI. [DEPRECATED] Using out-of-menu AI jobs for release acceptance. Restrict AI checks to the console choices. Prioritize all 21 manually played jobs, including the supported level contracts, input, status and numerical outcomes. Frame rate was correlated with failed pulls. Causality is unverified. Ordinary repeated clears, manual coverage and multi-device acceptance remain open.

### Frame observations and limitations

The field summaries in `Builds/FieldReview-20261215/live*/<run>/field-analysis.json` retain per-phase sampling and archive identities. In 0.8.16 DSR A median FPS was 36 at P1 and 49 at P2. The worst P1 frame took 556 ms including 456.6 ms of control work. Direct P7 was 51.4 FPS. FRU A medians were 53.9, 62.69 and 46.05 FPS at P1, ice and P5. FRU C ice reached a 694 ms worst frame. In 0.8.17 DSR A median P1 was 35.61 FPS with a 581 ms worst frame. Direct P7 was 50.25 FPS with an 86 ms worst frame. These measurements leave frame pacing open. Automatic checks alone cannot certify presentation, encounter parity or full-duty acceptance.

In 0.8.18 FRU A, P1, Ice and Pandora median window FPS were 55.75, 70.51 and 44.30. Their respective worst frames were 238 ms, 81 ms and 235 ms.
In 0.8.18 DSR A, median P1 and P5 FPS were 34.58 and 45.23 with worst frames of 402 and 105 ms. Direct P7 median FPS was 41.75 with a 93 ms worst frame.
On 0.8.20, DSR direct P7 A had a median of 47.67 FPS and a worst frame of 175 ms. Continuous DSR A P1 fell to 10.54 FPS (571 ms worst). Continuous FRU A P1 fell to 14.22 FPS (204 ms worst). These are retained as stress failures.
On 0.8.20 DSR B, P1, P5 and P7 median FPS were 38.50, 48.95 and 45.28. The worst frames were 115, 123 and 105 ms. The P3 worst frame was 585 ms.
On 0.8.20 FRU C, P1, Ice and Pandora median FPS were 55.83, 66.80 and 51.84 with worst frames of 86, 84 and 81 ms. P2 had a 730 ms frame with a separate 708.73 ms peak in control work.
On 0.8.22 DSR A, P1, P5 and P6 median FPS were 34.17, 46.14 and 36.93 with worst frames of 602, 103 and 145 ms. The P1 opening window had 491.81 ms of control work on its worst frame.
On 0.8.22 FRU A, P1, P2, Ice and Pandora median FPS were 47.14, 50.55, 62.10 and 44.61. Worst frames were 199, 649, 91 and 112 ms respectively.
On 0.8.22 DSR B, P1, P5 and P6 median FPS were 36.74, 40.38 and 38.90 with worst frames of 144, 884 and 121 ms.
On 0.8.25 DSR B, P1 and P2 median FPS were 37.57 and 50.45, worst frames 451 and 86 ms.
On 0.8.25 FRU A, P1, Ice and Pandora medians were 51.41, 69.78 and 45.54 FPS. Worst frames were 118, 91 and 84 ms respectively.
On 0.8.25 DSR A, P1 and P4.5 medians were 37.47 and 42.49 FPS with worst frames of 167 and 86 ms.
On 0.8.26 DSR B, P1 and P4.5 medians were 36.71 and 40.20 FPS. The worst frames were 464 and 109 ms. P3 had a 587 ms frame.
On 0.8.26 DSR A, P1, P2, P4.5 and P5 medians were 38.44, 44.64, 42.76 and 46.93 FPS with worst frames of 148, 871, 89 and 105 ms respectively.
On 0.8.27 DSR B, P1 and P2 medians were 38.25 and 48.26 FPS with worst frames of 424 and 99 ms.
On 0.8.27 DSR A, P1, P2, P4.5 and P5 medians were 38.50, 47.53, 40.98 and 34.85 FPS with worst frames of 239, 101, 92 and 704 ms. Candidate compilation overlapped P5.
On 0.8.28 DSR B, P1, P4.5, P6 and P7 medians were 37.97, 43.00, 41.67 and 45.68 FPS. Worst frames were 478, 85, 151 and 124 ms. DSR A P1 recorded 38.62 FPS and 164 ms.
On 0.8.28 FRU A, the ice, Oracle and Pandora medians were 65.71, 48.10 and 45.45 FPS with maximum frames of 82, 824 and 104 ms. C recorded 63.88, 53.95 and 52.01 FPS with maximum frames of 101, 85 and 76 ms.
On 0.8.30 DSR A, P1, P2, P5 and P6 medians were 39.07, 50.55, 46.83 and 37.91 FPS with worst frames of 579, 95, 90 and 146 ms. B had 8.23, 9.61 and 45.67 FPS in P1, P1.5 and P2 with worst frames of 650, 150 and 158 ms. B cleared the low-frame phases before the confirmed shield rejection in P2. FRU A Fatebreaker recorded 50.85 FPS and 119 ms. These are observational samples, not an isolated benchmark of the console.
On 0.8.30 FRU C, Fatebreaker, ice, Oracle, Both and Pandora medians were 40.47, 68.00, 54.16, 65.00 and 53.05 FPS with worst frames of 153, 81, 96, 119 and 79 ms.
On 0.8.31 DSR reference P5 recorded 49.20 FPS and 100 ms. A recorded 8.35, 10.97 and 8.28 FPS in P1, P5 and P6 with worst frames of 238, 213 and 249 ms. B P1 recorded 8.92 FPS and 204 ms. The low frame rate can affect weave timing. The recorded cooldown rejection and dead-target cancellations can be identified independently of that correlation.

### Frozen verification evidence

The original 0.8.14 core invocation without local CN data passed 503 and skipped 29. The table uses the rerun on the same binaries with the CN data configured. The first 0.8.18 candidate (`v0818cn`) failed one of 196 targeted tests because the fixture did not prepare a legal weave. The corrected freeze (`v0818cn2`) exercised both 39.7 s and 43 s. Only that second 0.8.18 candidate was installed. Filters can overlap. Counts are per invocation. Documentation updated after each freeze is outside its coverage.

#### 0.8.14.0 (v0814cn)

Frozen `3106` paths. Build `3b22c95b-5944-46bc-8e48-b3726a7f67f8` at revision `639328714277795455`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `21CEC138C15436C2B23E94A7B1B647653FC3058ADF7127539C981B69A52EF0A2` |
| pluginDll | `E20789BC50BA5B54AC7F03EA89B70A3BDE18E79FD8768A837F8E809C60E7D693` |
| relayDll | `D4771EEABE812AEA5FC8FD9E83A58EADD0264EE3DC48C76F6B624C634CFF8781` |
| testDll | `FE4B54BFCD7E77B5535AC51EB26B24A75D609EDB0D4CF0F2F6B7858E9097932A` |
| bridgeTestDll | `DE4612D805E53D1E0D3093C3B8C3BD73CCCBFF7F546246770646750AC724A62B` |
| consoleExe | `92B55E6D11682D8CA0C878771F91CCAF4725D4B0F9D098DE977965344EC1F794` |
| pluginZip | `DC4EEDD758982D1F3423CF49D9C62C718DEFC9CA3B23832EF72E8D87DD751DB7` |
| windowsZip | `7042CACF77FF808B7AEFA33ED7D2580F8F588B7F8D8556218A7F8530E1B2B24C` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F2 | 43 | 43 | 0 | 0 |
| results-core-cn | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.15.0 (v0815cn2)

Frozen `3106` paths. Build `d9b65568-0cb9-4ca6-8408-9c2ec7d61556` at revision `639328737271689109`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `E986DFD71B7952EE6DF79B9E6D66476E56B141F02D02FA8A7BA4E20EB15AAA90` |
| pluginDll | `3FD2ED343787B805755117EA97A0B30C33D5961C4A6DEEA825B9D5C99F258436` |
| relayDll | `869EBD6BC2078535456A7782D666C8B6D00391F215BA68341FFB97B2868F6478` |
| testDll | `B0B6C09A881B5F8BD480B46B56BC51D627FF376DED0A6FC65EB5DA4B1FCE85B5` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `D6C690E90959389D234C0146AE43FE1F804DC7AD46E2C0F2CE48FCB2119D068E` |
| pluginZip | `2FC43DD86A7E986AD3A855FC9BD8733249278269A107FEADFB5FB2C6260F147C` |
| windowsZip | `59BA5E316D10509E67546B556B9322A604C53DBC238EBAF01B6B1BC73F55AAFB` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F5 | 100 | 100 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.16.0 (v0816cn)

Frozen `3107` paths. Build `8868ffef-a4b3-4ad4-96ae-f3073610e8bb` at revision `639328772138436110`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `E26669987AB25F835B19A4296D090CB99C7112D4EF416E28FCDB2A3DB63C0E24` |
| pluginDll | `FF6500471B1B8D447DCEB09699A57E2255A727DE81DC9873FBFBB3D2F901CDEC` |
| relayDll | `F9524E8E1BFFDDB600F2D2800EB60C5703C63EB9C9759543075CCBDAD1082858` |
| testDll | `57F3852B08E49E2BC9588EAD6763F39CC3A0DEBA8D573F304E493D0DD7F358DC` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `E8C68115D3DB8BF9EAD5AD620305ABB4F9D7AF2A768C1AAF6DDD7138D842D234` |
| pluginZip | `09BEAA0301453CE3B0734E6F7C6A275FFB146FB4A7A0FE336FD02BF18358FD7E` |
| windowsZip | `6234680D1D98F2AF070654A3DBCB04905382E3AE1E672B9078A2A98CB47EE895` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F6 | 159 | 159 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.17.0 (v0817cn)

Frozen `3107` paths. Build `40c8555d-4ed0-43d2-82d0-525ed2791e20` at revision `639328795900306299`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `B2B812DF739092B0E056584D34FB4BF3FD01FD7698677EB8FFAC60F88FAA1F7F` |
| pluginDll | `6FE1206DD2ECC86E59D0ECD089806F9C0D277C443C57B3DA0F0B38AF0AD3A7D7` |
| relayDll | `B058178C4CC3102AAB79CCA0F60E1C0BCAF2A38CF2F20F17B09DCA82F542AE1C` |
| testDll | `FCEB8C3B991588CECD34188C79719B1D1BF592487C623C1957355CEC34FD22E4` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `D07A2E2F1A8CE40B1E58878E32D9C2140ED804FDE99EB81CF3DDE1BB53742420` |
| pluginZip | `E570D8C85677BD4F2FFF482A765E00ED01000626E6896D393D04DAE52AC161BA` |
| windowsZip | `D54460698EBC07602A0A929847C876D3EE638DBAA5A629F4CC326955CF3D30AC` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F7 | 176 | 176 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.18.0 (v0818cn)

Frozen `3109` paths. Build `83641018-909d-4bdb-a81a-8238fb971267` at revision `639328822956219731`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `5C0C2F8CA77300B02708B51D24C9A14BE7AE1035ACD78E641EE4787DAD18E078` |
| pluginDll | `9A5FF99CEE3FEEF4E170BF2E02510F8E2969B408DB5913D6432994524E82AB16` |
| relayDll | `988C1C90462EF5A8502A1D7F3D8897DDD9EC81BC740F7B9CDC6FE5568CCD5AE2` |
| testDll | `DD8BCAAEC6FC1346155CDB82F466DF205A41387981BD259107388BF089A9751E` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `01003827EEBFF6DB796A6DE1136157B2C05CA12D245227A0253EC505DF6266DB` |
| pluginZip | `7F843A7F2292CCF8BA082AC4ACBA7DF7D327033ECC55A6CEDA9F894E623F4A57` |
| windowsZip | `65551CB74156D0A34C64094CC145790755270828A5F6ECB676D1D4587B6E03F5` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F8 | 196 | 195 | 1 | 0 |
| results-core | Not run (superseded offline) | — | — | — | — |
| fru | Not run (superseded offline) | — | — | — | — |

#### 0.8.18.0 (v0818cn2)

Frozen `3109` paths. Build `3ad73288-c97b-4a97-8631-37ed0828f381` at revision `639328824999832488`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `13722D49FABC6C33B2EBBDFA3F6B8FF9813324357DFFF90919D722CCDB968CED` |
| pluginDll | `13553431990DA7DB758F0696A7C3FD4D0345A70136106E419D6E4329D09A5062` |
| relayDll | `445A18FD955DBFE57ED884AE2B24F4822521C8B47FD7700D807F67DB00F01454` |
| testDll | `3362230DD186854F927F5E2AA241FF0468D783E6A6CEAD492384E80B54B75CE1` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `7B9F3EFAAADBE4845A4C26B0653E6C7FE483BF80CB04BB5764A0C5D27B26FC2E` |
| pluginZip | `8E19DC8C95AE521A7C3C249D802864B1694E072757E209EFD290821EED471848` |
| windowsZip | `240B781D44D325CE5C2079CA089AA477AA2A2661F5802718B9A3203DCF948F23` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F8 | 196 | 196 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.19.0 (v0819cn)

Frozen `3109` paths. Build `6540b357-8731-4aa7-9ed1-14b176ea25d9` at revision `639328842317828047`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `4C3C968DB8CFCA27D28D83F7CEB4A9251B554D4C1DA4DEF64450BDAB0D15F223` |
| pluginDll | `B63023B6B45A4390BFA08C0DC5E1A96D243C4B8A2F04354D5A6EF4F0B45B459A` |
| relayDll | `82C809E3FABA9E031DA50AE3C0CA0D05FAD01AA60E2382AFC926A4475E82E293` |
| testDll | `62F50E0BCD3E311A844700A83705D4FA5CC520E4AE1B397C678BC5D6AB2A5DA7` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `4E0B6898AB65828969974E4E5DDB52D74954121526FE97E844D8A909CC12F70F` |
| pluginZip | `AF470692150628CBDEEC074517F859BB093CB30E695F7FA57B574CB1C2E8CA05` |
| windowsZip | `FBC63E7CFDD6EF13AFC9D71431F51E59EEC2CB0C66163C69E6461D0CC007B1D4` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F9 | 206 | 206 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.20.0 (v0820cn)

Frozen `3109` paths. Build `c9d31fc3-df27-45d6-b354-4a539a9dbfc5` at revision `639328855213050527`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `3BD63F03FA629474BC21AAF49A7D6C0CD29516C02F50D7E7A07637191078056A` |
| pluginDll | `70E8F637B6D30A3BF53E82A48A058E4A0E38B3011C68A2A66DC04F7EA0F24F78` |
| relayDll | `A0390417FBD7A82B77577B682339BB5CF9B4E638F5BEA67D7CCC883A70FA1E91` |
| testDll | `B128E09A31EB50FFBC8BD1E6D1A1B7D8D188B6E141EA9880FD38172F75A02206` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `7E52E01BAB57CEEAFF9F0468715A7F78D35F30DFA40C75254F2D7F9F50A9F198` |
| pluginZip | `5FE1061C5EA1C7CCAAA077F7EFFFDA39FB4F02C636378A983F559CCFD55353FF` |
| windowsZip | `E0A4AF455D14407A2181CCB5946879D9E015CACC6AE6E3F4FC369A820212C708` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F10 | 217 | 217 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.21.0 (v0821cn)

Frozen `3109` paths. Build `5ef06d2e-a68d-4e16-99d4-bb0fb02a76a0` at revision `639328874520249501`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `576360771686E38DCEC6A2CD49A91BED1AA7E629F6132E32F128237A5DEB13C5` |
| pluginDll | `31C58C066BB4BB9979827A4891DAF1522D8908A59B2E9A10B91C9401B357D760` |
| relayDll | `FB902E85EA60B46A3D7438E8E543A61804A2164FCDB2B01FA2C288FC245FDDF5` |
| testDll | `E6309B92FD3D982FAE69CC1A60C3C0074B306DC1C20B74AAB1C2B2710FDCD0C0` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `D40E2BE9AB531ED9F0C24932D5257E8B02FD7CAF795585055E853E29FF54466B` |
| pluginZip | `4E8E5F25C6BAC96B83BF585F7647CF96FC4C4CC982CED5A575709671BC201CB3` |
| windowsZip | `F6A0D88EA19B080F42F18AEFF94898401B72FFF96B595F784A86761A2299D785` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F11 | 219 | 219 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.22.0 (v0822cn)

Frozen `3109` paths. Build `e18b7453-ab45-4453-91d8-fe4aed22f2d7` at revision `639328885305363417`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `491F705777558B81AEA4F226DF01A57D79967CCCC59D7F6A5BCBB1B47EC8D422` |
| pluginDll | `95BB10C0548C0E99565709E0BAD2C246CD29A2CA0052BD60A66441C4803B829E` |
| relayDll | `9325DDEEFA7A816643ED68A7820EC4E4E734F3F8F56855546FF78849E4D598E9` |
| testDll | `DCD4A37C918F67F896C54714095418E04C793436164A50C79E0396380DE66747` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `F4B7F910D0E5EA3B6AF1D42279222A91D917A414D0DB8AB7E65F40EC9E2C52A6` |
| pluginZip | `2EAAE5DA4F97D38D280212356E6D1AC0B2A4E2391FC1C58D04F72E304ACB7F98` |
| windowsZip | `8FF82337FE3CEA34A1C9959F8802D9340A204B476775C2D3D5A0D9A0E1B964BB` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F12 | 224 | 224 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.23.0 (v0823cn)

Frozen `3109` paths. Build `4a86d551-66b4-408a-a90d-f4a704c89f96` at revision `639328909444864135`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `5497D67154C75B5F2AEFB48292613D482C4B8907F20EE43EF53E8A166EFA1C76` |
| pluginDll | `A6372126308E934308E9984932FDA9AD1B4D69DAE0FF209F5013A5FA4400A28F` |
| relayDll | `0C2073D8DA283C5C6BB4A6924D3F6BF873EDC547FD07E6DF7C56A29CEB494B81` |
| testDll | `7A278221209CD9B8B33FB4D40AEC8601382E97A688A195E35B0D16A4F0478FE0` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `5DB326C688E0791B59CD4099CEEDAF7D94F3D096169656FC395E79E9AE012F08` |
| pluginZip | `1EBF569F1E3E0068B3007D3EFBFDA8928A5EB9E8BC2E35C082750B0BFF71B101` |
| windowsZip | `3AD4FD22DB64476EC9B5C49F7AD40623012F4453D1FA2F32934D8874557BC7B1` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F13 | 227 | 226 | 1 | 0 |
| results-core | Not run (superseded offline) | — | — | — | — |
| fru | Not run (superseded offline) | — | — | — | — |

#### 0.8.23.0 (v0823cn2)

Frozen `3109` paths. Build `7894eb47-20b5-407e-87ee-721c1694b859` at revision `639328913517563733`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `F757A7EA72602D58D609512644CA8F3EC4799B27B1F7477B45933EE27A11B041` |
| pluginDll | `3B6DA5581CA4D84CB3A179A8FB38517AE3BF348AEDE236B091CA330E18A3DE6E` |
| relayDll | `CF23E01DC71934E6AB73A44E21832393EBFD80C473109AA9BEA48F55A927176F` |
| testDll | `3BB653957279564B2AD86EA848B62E2C401BF2B6B9D093256F0BC6099B985460` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `58D6A8E41D51139BC7E8E1D704AFEEA705AF6B58BAF19AB5315A183BE6D0D7B7` |
| pluginZip | `53266AB07EC2D3BD6FAB750E639F781580D3782F671C082C16B994FC462C58F3` |
| windowsZip | `ACBE3EA4F6920A57358F152003E5A375FF267A0026BCBB90DB3BCEA7F7826788` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F13 | 228 | 228 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.24.0 (v0824cn)

Frozen `3109` paths. Build `e680c2b3-711e-47bb-839e-07df993514d1` at revision `639328926487743354`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `1FED44822D561238B9D6C5CC79DB7A74C28B91C02B970B52D7C6A2046E3D5A7F` |
| pluginDll | `3488506DF73874688E56D1719BD177821983D1201FC8C3E612BF8E2C8A354BF4` |
| relayDll | `9EF53F49F7B62E552239953D7503BF8670A4594A3AA5A6A6AB178FB89CAA4E11` |
| testDll | `6A53D145C26722CF4A062A3528EC032DCA6E608BFBA611102D521D4D5FD5A352` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `C88D319D97ABD4472DC6367A88D0A460D0019DAECD467C9B7758905910E985D2` |
| pluginZip | `BD014D17EB2237A758521A079B59C599C29ABDC949AC41AF62ECB4D180BA4347` |
| windowsZip | `6931E5F98C3F264EBDB078D3A0BECC5C7AFC11AD84AA562C4C71A908AA03468F` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F14 | 246 | 246 | 0 | 0 |
| results-core | Not run (superseded offline) | — | — | — | — |
| fru | Not run (superseded offline) | — | — | — | — |

#### 0.8.25.0 (v0825cn)

Frozen `3109` paths. Build `6a878c3b-4360-463e-a538-a2dd0f6237e4` at revision `639328931803033448`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `BDF65C07FCDB50D06AB3B4C42CD97957FD4384EF4C1ECC019889D0427B03AA0F` |
| pluginDll | `28BA925FF9A238005159A0F45B82E2AC04D53F10C4AAB3431148C44E41814723` |
| relayDll | `14845F6B3FEC516B319422593D00451B134ED2039E479AA02FFC75D482B185A7` |
| testDll | `FEDA1AC88A0B5CBE8C576E2F0867C0DFCA5B833CBFEB75D26F4F45810DF5F3D5` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `C53C3EA7C8DC881BA98D2FCAF775C05E9F15B255C2DBF0E82C4FA95DF029E036` |
| pluginZip | `D4E6D904395766BFB541AA452103B3EE825C189897D8E99CDA96A2D4A23A4021` |
| windowsZip | `64277E031F4C1690DD9A72C2A2E9B2465B1B85BF125987F4B018C2B3C8BD0FCA` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F14 | 256 | 255 | 1 | 0 |
| results-core | Not run (superseded offline) | — | — | — | — |
| fru | Not run (superseded offline) | — | — | — | — |

#### 0.8.25.0 (v0825cn2)

Frozen `3109` paths. Build `f21eb06d-e762-4097-aa72-728b28005a48` at revision `639328934993444853`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `506A6BC995EE8340FFCD390E89282041822C756CBE1BBF11441F214BFDF6E7CB` |
| pluginDll | `B6B5C034E4480F5AAD1F097DA334B2C714D50249E5CEE32C40CD7047A8181EDB` |
| relayDll | `61006B98ED91974422DDA14FEC9C03DDC64363E40C51FD5A104EE3855D5B68CE` |
| testDll | `14F7E2958364C115C26640DF7250D880E0F9516C665781C89FDE2C977295472C` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `DD3D7572FF1BAE7978F3F860415E004115C9E5C665469668B122751CF795C6C0` |
| pluginZip | `37949FAB9AC5AAE3B923ED3B4D30AF3DACF8FF6D7C70F9F8A25D3759BAF75EDF` |
| windowsZip | `1D60E210FA077E5B9EA8B7BF67040FA77275DF1A84908AFA6A54D5A6D6D9D917` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F14 | 257 | 257 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.26.0 (v0826cn)

Frozen `3109` paths. Build `6ea62b63-6868-4ca0-8469-d2bf4a836350` at revision `639328953345551509`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `45B5EF562E39F7F82C21E920FF95F50F12DB875202FBC814BC73332D2E766993` |
| pluginDll | `17D894CCE1F1C6F1618584A0ABCCBF6BD9F2661D468999894E9AEB49442B54B1` |
| relayDll | `85F151FAD12796080D1349AEA8B568063A7B208DC9D5110DF05FC0833DBF5E38` |
| testDll | `87D08EA140D3C0E94F4FEAE52677AD0827AEC65C6006E654F5F6AEC1068FA9CA` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `D46EADC5A4955C62AE11B6C396BB98BF9D5C5754EFD2A6372364E3C1BE96C4A9` |
| pluginZip | `DB9582998510BB18DCD2B6A67BC6EDD1097041446EF61F15DE07BBCA28ABB744` |
| windowsZip | `35EBA1C50F228F8AD5B6E8BCD08C0FBF4679ED9C7549CB0EB48AE9C13610CB39` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F14 | 260 | 260 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.27.0 (v0827cn)

Frozen `3109` paths. Build `233d585f-df0a-438e-8fe1-0a4f39956090` at revision `639328971377514057`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `357DF595BC413CDEF473F0C0A82B752244368B6A236F9C1C1452C26CD96A6014` |
| pluginDll | `C6C00165676542A5C2585D0527F11A170ADFA2B6D7768B6ACC6A62F18E0B1609` |
| relayDll | `04915889CF8E42AE1F7F5DFCDFADD4AAC98E4840EC322C72BB4588141F5C2E6A` |
| testDll | `17949B5B8CAE224AE9F4A79AACFF4B46C591186CF7EF9C79E8CFDA5C82A35A9A` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `1A234E43C692861258B9FC98F2F707962C8782EC365EF6142D49629F88329009` |
| pluginZip | `1764E189D81E6624E4680C0DC6961E13632D7BDDB0ADD543E9EA83C30B50FBF5` |
| windowsZip | `44D11FB93736B6648FE8530AEDC049F1C31797FF8D0F172780DC37495D9C39E9` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F15 | 282 | 282 | 0 | 0 |
| results-core | F3 | 532 | 532 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.28.0 (v0828cn)

Frozen `3109` paths. Build `e3001e02-4361-4ada-95ef-011560450bb0` at revision `639328990766700598`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `7CC276CC55EA7841DCB04F5596DA1638768587283EE074E71B6FFE0714D88EA0` |
| pluginDll | `23C566F89038501C2E361F8E8F2E4F4E01F53E4FDA62222CDAAB4E2B8E37E741` |
| relayDll | `EEA40503B81467B8EE3EED4A2AC138F13DD73122B6F3700F7DF9F587B8B7C74D` |
| testDll | `59BA65A31E0EE8F48B7AE708E1251343C90123D9CA4D789CB67E7DEEDD3DF562` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `C2D3367E05E1B64FAFFDC0A5F4FB0862445D785659C45A74279214D6B3C039E5` |
| pluginZip | `44378E5AABD58463B6788B00CF3AF9E15A48252D036D81C77A85EF70397109C4` |
| windowsZip | `5F54BC8C82A2DFFB85149FA9AFCD2F91C95E58448A178A18060B124343537E88` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F16 | 293 | 293 | 0 | 0 |
| results-core | F3 | 535 | 535 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.29.0 (v0829cn2)

Frozen `3109` paths. Build `82f13efa-9971-4d53-9d24-9e7304011bb7` at revision `639329017905756803`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `D782D2586B66FEB2D3137C12154525F3C24BA4D6A86ED2CF751F07B2B069EC28` |
| pluginDll | `745BAD3F3785E58225B0DFC1143BD3B1C27E166AE615AFA18355CFA498BAED81` |
| relayDll | `34C1831BF581867E53E794EF9C63573A23ABB0AAAA37F46C174785640EFAB8F2` |
| testDll | `B84D67FA98C1E4507F04E4DB64FA886038FC282EBEC336080F755246A2A3BE92` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `1484EF9E44A4F6AA1FD9AF33E41E4382BEAD1C61E5FDA4B1B86F19448FE14CAB` |
| pluginZip | `B16C7162F89ED3C242FC564B8F7FCC2DA53AA1FBF05647363F98D148D53767EB` |
| windowsZip | `A6443EE7D96AE84B89143EFF0F4857C2C5B3E833016BC88B401A07BAC77EF912` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F17 | 317 | 317 | 0 | 0 |
| results-core | F3 | 535 | 535 | 0 | 0 |
| fru | F4 | 31 | 31 | 0 | 0 |

#### 0.8.30.0 (v0830cn)

Frozen `3109` paths. Build `f3910588-c2aa-4723-9d5a-b5a441ee7a10` at revision `639329038474090399`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `DFD6D98CF9B89D01CFB245AA8EE48B5000B1C979CC36D533FE1DFAFA5412D714` |
| pluginDll | `38E488D49E138F5E4113ABA49201DCFB9FC77383F3F1D59E1584601676CDFA9C` |
| relayDll | `193AD4126247EAD6DAA3877897A0F6CF07B885287CD7C09CA450744D90B5E5CD` |
| testDll | `9696934A3138A9947575A785697C0414DDBA4472A0892C9E6F6025D0661AFC8D` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `87E53DACE4E91639028B415B31BE38C028B226F6355A415CAF39AF7B38970237` |
| pluginZip | `310A19826471321C3AFE0C1F371C1E4A805F0239E3941E239D937FA7333F5F5D` |
| windowsZip | `F3D2ED23BD711E691BB5C4E0BC4A1ED17F84BF0A6AAF169011770E94FC618AD8` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F18 | 320 | 317 | 3 | 0 |
| results-core | Not run (superseded offline) | — | — | — | — |
| fru | Not run (superseded offline) | — | — | — | — |

#### 0.8.30.0 (v0830cn2)

Frozen `3109` paths. Build `d29db02a-204c-4e74-b3ee-6b0131865f86` at revision `639329043424819170`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `AD8CA1BC06E410E1EBB6CD3330CBD41F1CDE546106477A0C38B446E91E5F6011` |
| pluginDll | `B44A50E1089CA2447183854DF7FFB277B58E4A5F6E85C4D9F7ACCC69EAAB48BE` |
| relayDll | `5187BE56A739CF788D05D75AEBE79B0E9C30C3039910A41784A1DACECFE76C22` |
| testDll | `9FC3390F00C39B589BFB664AB31274F7E0B73AE47C04D49385A1C1AC10DFA97E` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `FE1FEBCC8B9DA4BB91786A68C7658388E524939DDAA87BE32722CFF923472EC0` |
| pluginZip | `3AE6D906BDE5C2F35D5086E415505BA2CE6426EE6D10244D77757A469941CCE3` |
| windowsZip | `9B8C30C329BEA3C8F8A3E379EDD0078B21FF4DC34891FD13E84705FD228DACC0` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F19 | 3 | 2 | 1 | 0 |
| bridge | Not run (fixture failed) | — | — | — | — |
| targeted | Not run (fixture failed) | — | — | — | — |
| results-core | Not run (fixture failed) | — | — | — | — |
| fru | Not run (fixture failed) | — | — | — | — |

#### 0.8.30.0 (v0830cn3)

Frozen `3109` paths. Build `8dbfaffa-53ae-4b5c-ab9d-304572dba9c5` at revision `639329044201149121`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `1F495745B6122005CAF031BCADEA62110A056A8023575C1A67CE72FF6D9D7CBF` |
| pluginDll | `BDACC8788AB72DB4C4325EF19978C6F142AB31BDDF3D91F1E1E8ADC38EE1FB4C` |
| relayDll | `853447E1373DDEF34987C6A664836C722BAFBDAE4E41AD7DFDBE2F46261F3CB1` |
| testDll | `2C721D916F9C4BC7FA45764B45C9AF77BDA179686FA0B570A2360A6ADD35F698` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `0BA70D59D3133A218A5FBD60335223EE9E2C86581E8506BFA46384A63D2FF02E` |
| pluginZip | `00E376531FDBCC1F8DF50E981FDBE5A7C45C2D440BAD937C6AEDA61C7AE30B41` |
| windowsZip | `527E08157F63038CA09D0BBE20E31ADC84C976D7038C2BE1385E490A468EAEC7` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F19 | 3 | 3 | 0 | 0 |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F18 | 320 | 320 | 0 | 0 |
| results-core | F3 | 538 | 538 | 0 | 0 |
| fru | F4 | 34 | 34 | 0 | 0 |

#### 0.8.31.0 (v0831cn)

Frozen `3109` paths. Build `efb131b4-1247-46d5-8a7b-76b70ddfd398` at revision `639329064739639473`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `774D7A2BE3B2A6D606A7850CD1F4E89109851EE9CD777C883DA777709D0AFD91` |
| pluginDll | `C7B7C15E9E5A89BA201894B24E6E600103BE03FD7E44619E348D6FBAF9EB532A` |
| relayDll | `27D4F44BEB503B1B614D5FFADBCFA9671A7791F65E0AA806F4D9340EF4915D58` |
| testDll | `BA37B8262C27F3CBA01CE0A63EC6F316082B5DE3BB8D7D103D85B59F0A26785C` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `09CEC661A2D511857F4A12319438E17BEEE0C4C921F6724E7526B3CEFE675506` |
| pluginZip | `75C42365DACF929EB236BC197E8D4224545D77FE9A2FD62D37B1DA929157DB38` |
| windowsZip | `65F383BF2AF5E209804E2E1A441DE300EFC16F04BF0945AF2D2209C92FFA0036` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F19 | 3 | 3 | 0 | 0 |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F18 | 327 | 327 | 0 | 0 |
| results-core | F3 | 544 | 544 | 0 | 0 |
| fru | F4 | 34 | 34 | 0 | 0 |

#### 0.8.32.0 (v0832cn)

Frozen `3109` paths. Build `97f52d11-f265-44ba-8ea7-4a1d10d8659b` at revision `639329085200457957`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `1153F5A930A81872CFB99E85011BAF213775ACC3241F9CFAC1EF719864806201` |
| pluginDll | `1298707352667C469F0ED4833A2873F7B8339E828F15D11DDE9CF3C9A3C5059B` |
| relayDll | `5AE9BD6A611F2C4A088F43CEDCCA8B9F08CA8AB676A603090790F480E78FCE1C` |
| testDll | `6E1D8231611424D51C76F79657E7EE1A3C9F25A819CA9F73DDCABDE9265F9750` |
| bridgeTestDll | `86B072C68FEE869A02A3E85CF15431C1DF3D70FC2F4D5547CB01AD0C2CA9B8D2` |
| consoleExe | `C32376A61FE8E0FAE2EC26A6BB739C4D407FE3B6B2F4930496BF720B2BF554FC` |
| pluginZip | `AFEB1EC7AB1FEB8BD5DF81D485222BBCBBC45802DAC5D349ECEF57BF89A71CD4` |
| windowsZip | `B17CCFD8C7959E01172FC2CA29D6B95630141F55D1671792F8C54E86EFB8B108` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F20 | 4 | 4 | 0 | 0 |
| bridge | F1 | 121 | 121 | 0 | 0 |
| targeted | F21 | 329 | 329 | 0 | 0 |
| results-core | F3 | 545 | 545 | 0 | 0 |
| fru | F4 | 35 | 35 | 0 | 0 |

#### 0.8.33.0 (v0833cn2)

Frozen `3108` paths. Build `510f4f77-1069-41b2-9e6c-70e32d3ea57e` at revision `639329105484971584`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `6B24025C07FE3991C1D2FC77B4E90A4D158709D168049C0AAFA9DE33805B9713` |
| pluginDll | `67DE954FD4428DCD3BD26CA03EE860204D908B852C987196869B239BD8F08979` |
| relayDll | `B3213086BF5F164C4EDEF99EA2EC82E1B93671EC3C1ADFD5B00D2144E57A8EBC` |
| testDll | `E857150A6CCDB9A832E6A4EECD2D1486A2A474486EDBDD4A632BBFE6DD74F2A9` |
| bridgeTestDll | `52A72B972350EAC90A65353976DC34AC4ACD8FC5539619187DEF1141F46D9614` |
| consoleExe | `E82BECE9A355F8ACFC755616028B63D5E522CEDB88C345EE7F839AD16F47D395` |
| pluginZip | `1433B796332FF141286CE6897FB03CF35E92189316F7E143D08000CDAED17EFF` |
| windowsZip | `DBEC762AFCAFCA924D527B5525D39E235DEE6C7E7C5DFEDBD91E9403F8C94BC6` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F22 | 7 | 7 | 0 | 0 |
| bridge | F1 | 126 | 126 | 0 | 0 |
| targeted | F23 | 363 | 363 | 0 | 0 |
| results-core | F3 | 545 | 545 | 0 | 0 |
| fru | F4 | 35 | 35 | 0 | 0 |

#### 0.8.34.0 (v0834cn2)

Frozen `3109` paths. Build `3469c134-bfe9-4696-9e7b-f1fc7623e200` at revision `639329148756361877`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `6ADB4490B590670B75A351FD800A2C1C151B4B14DCD3824870A7A3AC726DD5F3` |
| pluginDll | `87FA4ADA2152A5B60CBAD9A14460AFA067751888E5047230D828A5BDBA3E719F` |
| relayDll | `2C883220361343580B6A544859C29D48375E95985B6F1B7CDB88B57214260907` |
| testDll | `DE43B7C5B234CAB8427D1DBD28BAA868DF7AE5D9BA4509ECEEEF3460790752E6` |
| bridgeTestDll | `4830E766CE4C80D0C09B50DD99E68AF7E29F1C1D553A948603C22BAA39DC87B8` |
| consoleExe | `38D69B5CC38CA3535F912909373E322D7B211E3A62DD6BCE0EA475115C091543` |
| pluginZip | `F13099935A855FFA12759349C2A27F9D2809B1AEAE1109301BA3925EDC47D0AB` |
| windowsZip | `9991FC70A1FBE5F33991C72AD13AD39759FAFC9F7D8F44E189F200B75C17461E` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F24 | 166 | 166 | 0 | 0 |
| bridge | F1 | 126 | 126 | 0 | 0 |
| targeted | F25 | 520 | 520 | 0 | 0 |
| results-core | F3 | 548 | 548 | 0 | 0 |
| fru | F4 | 38 | 37 | 1 | 0 |

#### 0.8.34.0 (v0834cn3)

Frozen `3109` paths. Build `31b15170-e84e-4547-9c1c-882a0afc37ec` at revision `639329171451069617`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `BDFF848020A347C23D2FD4F269AE6E73B816FE610DA451735B1992ED1FAF3647` |
| pluginDll | `5A873E0F40A1A6C40435A16B6C6BF35CEF7236A938473504AE1B3F60E5A9D9B7` |
| relayDll | `45BA4DDE70AFFB3900360F58AE05920956612B3F587A61170152BAA4C04F740B` |
| testDll | `ACDAFED74440FBA0025798F30F71B469627887EF528FA1D019492A8CD568C32D` |
| bridgeTestDll | `4830E766CE4C80D0C09B50DD99E68AF7E29F1C1D553A948603C22BAA39DC87B8` |
| consoleExe | `DD40C2F5DDB95A87882084748DC1503A8EF98A16FA022F519780C4E31D74A2C6` |
| pluginZip | `EAABBE182DEB5F56C8EE9247C3E2ABBDB953B3FA4B81BF72EEDF2F04D9B22AF8` |
| windowsZip | `CD571DCD97D4FEEF7EC278ABEF9F342791B9EC59F96A8DE687B9746FEED1A87F` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F26 | 167 | 167 | 0 | 0 |
| bridge | F1 | 126 | 126 | 0 | 0 |
| targeted | F25 | 520 | 520 | 0 | 0 |
| results-core | F3 | 548 | 548 | 0 | 0 |
| fru | F4 | 38 | 38 | 0 | 0 |

#### 0.8.35.0 (v0835cn)

Frozen `3109` paths. Build `0e3fb5a0-7054-44e2-8642-aeb645b939b4` at revision `639329213202348422`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `49330461948FB610B322BE88CA672A7E33B29A944603C09410B64505033FD8C9` |
| pluginDll | `7326AF67FD860B880A34E733626BDADD447A02479DFD6B95E69FBDF7F7DD9530` |
| relayDll | `A379EF5A64C79218D67DDAD32CDC567B080098F080599D7F81492BF079E6AD9F` |
| testDll | `385F7866D475281E98A9E0EF28E04D16FF5B96BF83593BBC76AD5D42430AC6E9` |
| bridgeTestDll | `4830E766CE4C80D0C09B50DD99E68AF7E29F1C1D553A948603C22BAA39DC87B8` |
| consoleExe | `6797AF6320A390F991C7B3AF6F1DF5ADBE8A45E6EC29048DE9B515AB464F17D0` |
| pluginZip | `53EC8033F2B670A377BF27BF6EEF73901D2A8CEEB5B98CC7894F8F12BFEA9941` |
| windowsZip | `F0818D39F859E0DF2E935054383C050AFA4E393FAE51F8AF28E10C8EBF0600D5` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F26 | 171 | 171 | 0 | 0 |
| bridge | F1 | 126 | 126 | 0 | 0 |
| targeted | F25 | 524 | 524 | 0 | 0 |
| results-core | F3 | 552 | 552 | 0 | 0 |
| fru | F4 | 42 | 42 | 0 | 0 |

#### 0.8.36.0 (v0836cn)

Frozen `3109` paths. Build `dc233f50-b815-4c24-b798-5df0edca89da` at revision `639329258008908910`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `2D17A3C0BEB0D34B3DD62E5C24781498C0F2278598080B06C15B69B8E89791CD` |
| pluginDll | `763413254B21AAEC765E1B2CD59B533CE900A7ADEE930CA16165193E870D25A6` |
| relayDll | `1E5C8D026FB0F2F6AA4B980C8BFA05F3D033A0C55A1FC06E20AED9497D320727` |
| testDll | `B02C4C71BD58AB68FB3A29404A1248C10711F3BAC7387F0D7204C02EAFBDBA6A` |
| bridgeTestDll | `4CAD589F67A99820FDB75EAFABF763A096C6123BF252BA25B4539475B204787F` |
| consoleExe | `8A2C7B76BC316EC8AA97685CA11741844C6F1E240625A54F8822ED8187C3DDE4` |
| pluginZip | `D18E5D61DC24F25ECCD9B8F5DE56224B5714F818859E72C614EA1DB3ED839AC9` |
| windowsZip | `F27D23160913F8781B933B1FF1652CB2C1798F427D9F086A06F21025A995E003` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F26 | 174 | 174 | 0 | 0 |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F25 | 527 | 527 | 0 | 0 |
| results-core | F3 | 552 | 552 | 0 | 0 |
| fru | F4 | 42 | 42 | 0 | 0 |

#### 0.8.37.0 (v0837cn)

Frozen `3110` paths. Build `54f1b419-813c-48e3-b0fc-369f7d32ac89` at revision `639329304608665479`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `0A7E13B746521497818665AB9DBF17EA2AAFF0B7F6B7A7680D9489B89BF53BFB` |
| pluginDll | `5E9FAE1AF37F340DBAD1ECC35D8761B644A46E1432D730E8E80E6F7DE96FD93A` |
| relayDll | `1462935BBABED4D0C0008B64DED1A7FAAB917EE464F5E43DD4A1E1DAB68E3A04` |
| testDll | `E7500D26C509D7B594AB7205F7C9BD52BD984EE9F09305A1B12FF0544DD6129F` |
| bridgeTestDll | `4CAD589F67A99820FDB75EAFABF763A096C6123BF252BA25B4539475B204787F` |
| consoleExe | `4E77E3A0836FBF72A0FC033BDA8040E94C3EA965094381F6521D164738283881` |
| pluginZip | `B1E1F55CBA76A39BE16DF23FC5CBFB0404A69D442E132F0A02B1C922EAA2C92D` |
| windowsZip | `C294BDEFF6050502D44724CD5E8AFBBE00C68FBA4215362CDD02DD6C447D4807` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| fusion | F27 | 206 | 206 | 0 | 0 |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F28 | 559 | 559 | 0 | 0 |
| results-core | F3 | 552 | 552 | 0 | 0 |
| fru | F4 | 42 | 42 | 0 | 0 |

#### 0.8.39.0 (v0839cn)

Frozen `3110` paths. Build `78ed55d6-a722-411c-9789-2785f698464a` at revision `639329376964082052`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `6505404B95FF1C913EAAB5BA0E556E35E3F98E180026485D011C82D79FEA0558` |
| pluginDll | `63B60BB98B0DEBDE7C2476FCC235FC127EE2BC6673F166E62287AADBF9B62ACC` |
| relayDll | `604E6FC373E2F234FB6C977DEAA9E25ED95157B0C432BB1C263AE5E5FE56B575` |
| testDll | `7594A72AD50008A48F0E3F734730A08EF7D7C6E41C9836FFC5247B451685285D` |
| bridgeTestDll | `02E83BDDD7E5A5EC62A1582921ABD7152ECA8B2A5654DCD6E93CBDF6AF4B8B7A` |
| consoleExe | `78F5662052672AFC80E70700EA945AD66F03FF075173BBF54066234D8514C146` |
| pluginZip | `B9C4DE7053B442780EB7939BF20C79B6B7ED27795ADC33CCB6BA7C84D71FAE20` |
| windowsZip | `37B61B3C78B1797AE78439ADDE4AF5D0869201D3FD27015243D6A9F8ADCA7982` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F29 | 95 | 95 | 0 | 0 |
| results-core | F3 | 552 | 552 | 0 | 0 |

#### 0.8.40.0 (v0840cn)

Frozen `3112` paths. Build `0a978d75-596f-470e-ba3c-2de0d885f706` at revision `639329453156951372`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `440CCA899F7D8AC05ADE31AB42290F4523C0E8E8605ED46F19B4F557CFFAB3CD` |
| pluginDll | `96391D26D0BD0B408718EB6FA953DEACDCE04744CD0DD35F3EB69A0330C1E2CA` |
| relayDll | `286B8F3C41C88F449914F4EA8E9F4060F5F380A8464DC9A5A27875E6AC8B9D04` |
| testDll | `355270F402CC19CEB78B82079BE45B80F5F7D57435EC6CB0804088E093F32A50` |
| bridgeTestDll | `02E83BDDD7E5A5EC62A1582921ABD7152ECA8B2A5654DCD6E93CBDF6AF4B8B7A` |
| consoleExe | `DC622807FF86331739E3C2332378E9739F35D5741EB002313421F8E21E862DB8` |
| pluginZip | `582C23FA749F259662A1A7B0AE2D57746C1182D3370484819CD2BAB91BCEBF55` |
| windowsZip | `5C70D2863037E8517CD01FA3A092CAD08B53B4BF522D23FEEF62618A2244C68D` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F30 | 146 | 146 | 0 | 0 |
| results-core | F3 | 552 | 552 | 0 | 0 |

#### 0.8.41.0 (v0841cn)

Frozen `3121` paths. Build `1d8234d6-506d-45e1-84d5-71e3c9a79355` at revision `639329488111760288`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `62AAE82C2438D596F80A73FA6F24F13CAFEAB90FEE0A8443AEC8D129DDAAA276` |
| pluginDll | `FB7255F1B0BEC36E1C2871947FA7BA59B424DFF6BFD148D2904A968B8B366F81` |
| relayDll | `4A56F417CBEEC25CFFA038125D0B434E7928EF2FDABC7DFE5DD84500C540C452` |
| testDll | `500470F74708D88322772D98FBBCCB4993F2DA345C35EFE3EB4399AA685E589A` |
| bridgeTestDll | `9C41077DD3F52B1AFFE345826E61F6FD7DD79F152C236BB39954F823DC5BA983` |
| consoleExe | `F671B03BBF4B1056DF7EF0B3A420BE184441D6DE84DE7CD08F44ADB86D240D65` |
| pluginZip | `3524C0EC035825FA153C71D1CE64AC0628D36F62A11CCA36F10E4CBD9606BFB7` |
| windowsZip | `F624A32FB14B4D18BE38F8C74E48F3EA41A11B3AD0989B3A45E0B03173639D8C` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F31 | 196 | 196 | 0 | 0 |
| results-core | F3 | 552 | 552 | 0 | 0 |

#### 0.8.42.0 (v0842cn)

Frozen `3124` paths. Build `8e00cdc4-4f19-47a5-8037-bb4dd86757e9` at revision `639329521068312461`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `66BAC7815074CE92A1320E7144A8668F55533149B11901E4EA8E4137B4476811` |
| pluginDll | `C16459A287834C7E47F8B388F266B675B676A2BC8AFC9F4F5C03B45AFFB623C4` |
| relayDll | `30C35AE83A6CE08813D1A259ADAF5F2A1B56C58811B0CE89523F4FEF62DD2A53` |
| testDll | `ABA8D87DA1B2109479844900EE12988021E4EF2CA7AC7D68A4BED11D584E2974` |
| bridgeTestDll | `9C41077DD3F52B1AFFE345826E61F6FD7DD79F152C236BB39954F823DC5BA983` |
| consoleExe | `6762EEC17AAB4B6BCFD6400B2843C4D209C21199916EA9CAB4C4ED1CEFB80FAF` |
| pluginZip | `02EBB052CC4E1C1B1A7F4270678A42BAB5536E99A9A5BD08AC7E9CC16B86E6CC` |
| windowsZip | `993C22E911A003CB5F3D92F4DAC52092D7C69C3F8E43543E8018E0107AE98BD2` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F32 | 289 | 289 | 0 | 0 |
| results-core | F3 | 555 | 555 | 0 | 0 |

#### 0.8.43.0 (v0843cn)

Frozen `3128` paths. Build `459e28b2-8006-4dfe-92c1-6dcd57ecb61f` at revision `639329542739856816`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `48049E9C9FC6AE1242FB3E785A4EAC58EAE74556729FFB723ACE84347BA008FA` |
| pluginDll | `824450D8971647009BAD7B30D04F018E3980694E65D639E4417EAA126E885769` |
| relayDll | `E4F3A7C7E8B3D83A98EA31E36B47CFDAC723AC4217190418B7FEAEC2EEE19174` |
| testDll | `775357C0151015F54D42E6B147EAAC9FFF81C7A9750634BA7A6770844A74DE48` |
| bridgeTestDll | `9C41077DD3F52B1AFFE345826E61F6FD7DD79F152C236BB39954F823DC5BA983` |
| consoleExe | `8A966A7F83D54D4BE1CED061070C6DC741B256F1680D47D22F4965FB392B41FE` |
| pluginZip | `A25EC834CA5930811776E38D4CEDCE2E126C740513E948CF867F31797B264ABA` |
| windowsZip | `C4C883FC41736D1FAD34E5378E7B3A73A7B38EAE01B93A6249A275A6637A8055` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F33 | 444 | 444 | 0 | 0 |
| results-core | F3 | 559 | 559 | 0 | 0 |

#### 0.8.44.0 (v0844cn)

Frozen `3140` paths. Build `5da792bc-5a37-4e59-979c-ad528395474b` at revision `639329590819282120`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `4C6C793A335DB156D00B976FFB1E86D11B3F9125BE1E5CB43A2CAA5BFAE77BBD` |
| pluginDll | `206F94CE85D44F670A44F879F78096068B38097D3CCA29A308A85601468669FE` |
| relayDll | `02A443F47DF6BD139BCAE804EAB3CE5C024966F198AF44024CC47B7016CC9DBE` |
| testDll | `075A114C05D960273B08B88FFDDD5C154944B9A5C8DB62EB7924EA0C65E71ECF` |
| bridgeTestDll | `9C41077DD3F52B1AFFE345826E61F6FD7DD79F152C236BB39954F823DC5BA983` |
| consoleExe | `AA2EB4E791813D67D4236D4AEC88B1C266BDB9F8FFF7FBA7E2C327EC543B6DAF` |
| pluginZip | `7B0261DE5F41119C4201974D885C795C5B53AD6B514DE880018FCF03E6ACA2B1` |
| windowsZip | `CC0BC561E0DEEEADA298D552D7873DEEF6A52EF0E90743395B325CCE4E1C0534` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F34 | 552 | 552 | 0 | 0 |
| results-core | F3 | 564 | 564 | 0 | 0 |

#### 0.8.45.0 (v0845cn)

Frozen `3147` paths. Build `01c33962-f7c9-4631-87b1-dc82fe925a13` at revision `639329619085463677`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `7EEE6B5E5390F1F14E6000E9A27D2CA926D51DF48FD016B0FA1A1B3385E8F834` |
| pluginDll | `DC3E8BFAEA813C66FD2EE8EA0ACD16348F5D6A50545B074BE2081780D180DB57` |
| relayDll | `D05FC6144D57AE77B7EDB771ACF815C8BC9248C9D17C8294BE6CB0BAB5F19CB8` |
| testDll | `0E2572147B5E7161FF73539D592D08D359E22AE283E10D48D7E60F6C82E54926` |
| bridgeTestDll | `8A953293432AF063CF355DD067C9FE1BBAFE56249F4DE13E80F376ED77B9E2BE` |
| consoleExe | `280A52C29FD007E3BC0EC8D8306D9134AA6F34708B7E7245C9A074602FDB39EC` |
| pluginZip | `634FC66EBC495E82F3B47A7601F7241A34B257FF3629026B233CD716352FDE2D` |
| windowsZip | `77C820C2524496B9C1322BFE2D85BE150662963A339FD1AA70AE71D6B99FBB5A` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F35 | 1233 | 1233 | 0 | 0 |
| results-core | F3 | 564 | 564 | 0 | 0 |

#### 0.8.46.0 (v0846cn)

Frozen `3153` paths. Build `415c5b8f-ec12-402b-b177-d5f57880bd82` at revision `639329648084937514`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `7A8A05C2C60A74B1E0DEC9E635E053E04C0A7A0CA736E9F405AE4A4B13F967D7` |
| pluginDll | `2911619FAE3472FC012F857287CBDAF6A0B56428DF957F47C2DEF15B4E3220FF` |
| relayDll | `E7F6D152607CF3844FD399B92407160746F56E8878DA5FBE1B49BA6C0F998E54` |
| testDll | `87F9B46F42C3BC75772E244287B61FC360DDE248B0724925883942AE135A032A` |
| bridgeTestDll | `8A953293432AF063CF355DD067C9FE1BBAFE56249F4DE13E80F376ED77B9E2BE` |
| consoleExe | `D8DB4E737B4580C277BE5C26278F3088B44486613473E43E8B91492AD6D162ED` |
| pluginZip | `5361FB8181CA093C37C1C0DE46A725302F57EEE2A803576470A6D9DB2C3FCB6B` |
| windowsZip | `493CF54B955039440F7C4F16A5D1997D30E0BA8158135156F553F8551C2AE775` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F36 | 1280 | 1280 | 0 | 0 |
| results-core | F3 | 564 | 564 | 0 | 0 |

#### 0.8.47.0 (v0847cn)

Frozen `3170` paths. Build `cd383856-1d4c-4122-8823-373a6485bb82` at revision `639329693712060136`.

| Frozen component | SHA-256 |
| --- | --- |
| sourceManifest | `0739401E7D35EF87D23992B19EA2E07DA9097A7F27B01289BE740773ED763058` |
| pluginDll | `AA354B1DB017D155CC156AB7058AADEEB209AE9DD5F1005C10D34F8F589B73CC` |
| relayDll | `0ECE284AD00499EC50A0CD0A4D28C2DF9CA3D385659A476EB1B0B20185F89F6D` |
| testDll | `8215CA245D7DCC65DC9A8ADDE1E92378949FADCB765F617A4D7D3E65B982CE4F` |
| bridgeTestDll | `8A953293432AF063CF355DD067C9FE1BBAFE56249F4DE13E80F376ED77B9E2BE` |
| consoleExe | `A13E180E023106507F09FF6E56DA824313A4775388E78F3CC54B27401BAA01B9` |
| pluginZip | `D4B198AFBDC91ED6C5902D5907BDA90B1B8F688C7724107B6EFB7B5DC054C6C0` |
| windowsZip | `F7ABE93CC23DBBCEA9C9B54DCC3CF4AC5337FA7CEE63B9CF98E49B779BD8FB12` |

| Suite | Filter | Executed | Passed | Failed | Skipped |
| --- | --- | ---: | ---: | ---: | ---: |
| bridge | F1 | 127 | 127 | 0 | 0 |
| targeted | F37 | 601 | 601 | 0 | 0 |
| extended | F38 | 770 | 770 | 0 | 0 |
| results-core | F3 | 564 | 564 | 0 | 0 |

#### Exact test filters

All suites use the frozen release assemblies, single test host and zero NUnit workers. The core invocation uses `Tools/encounter-validation/test-encounter-core.ps1 -TestAssembly <frozen AnoMech.Tests.dll> -ResultsDirectory <suite folder>` with the installed CN SqPack path. The remaining suites run `dotnet vstest` with the filters below.

- **F1** `No filter (entire ControlBridgeTests assembly)`
- **F2** `FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F3** `FullyQualifiedName~IndependentArenaRunsTheSelectedBardThroughItsSongCycle|FullyQualifiedName~SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach|FullyQualifiedName~NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition|FullyQualifiedName~PartyCastObservesDisplacementWithoutNavigation|FullyQualifiedName~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling|FullyQualifiedName~EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines|FullyQualifiedName~CombatDsrLeyLinesTests|FullyQualifiedName~BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd|FullyQualifiedName~BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter|FullyQualifiedName~BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease|FullyQualifiedName~BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs|FullyQualifiedName~BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand|FullyQualifiedName~TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline|FullyQualifiedName~ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff|FullyQualifiedName~BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont|FullyQualifiedName~ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast|FullyQualifiedName~SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel|FullyQualifiedName~BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty|FullyQualifiedName~SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge|FullyQualifiedName~SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand|FullyQualifiedName~BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks|FullyQualifiedName~DancerCanSpendOnlyOneDawnPerTechnicalFinish|FullyQualifiedName~DancerTwoTargetFillerRespectsTheActiveCombo|FullyQualifiedName~DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton|FullyQualifiedName~OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets|FullyQualifiedName~MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry|FullyQualifiedName~ContinuousP5KeepsTheGaugeEarnedInRescue|FullyQualifiedName~LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan|FullyQualifiedName~EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|FullyQualifiedName~EquippedDefenseReachesItsRecipientAndExpires|FullyQualifiedName~EquippedAlternateUsesItsOwnRepeatedAttacks|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak|FullyQualifiedName~PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora|FullyQualifiedName~ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady|FullyQualifiedName~CombatPositionalTests|FullyQualifiedName~PositionalPotencyRequiresTheRealComboForItsComboTier|FullyQualifiedName~FangAndClawGetsItsFlankPotencyWithoutAPose|FullyQualifiedName~Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth|FullyQualifiedName~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|FullyQualifiedName~SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence|FullyQualifiedName~CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts|FullyQualifiedName~CnConditionalReaperKeepsEnhancementSeparateFromBase|FullyQualifiedName~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|FullyQualifiedName~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|FullyQualifiedName~CombatAttributeTimelineTests|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~ConfirmedEnemyDamageTests|FullyQualifiedName~NpcHealingClosedLoopTests|FullyQualifiedName~OwnedShieldIncomingIntegrationTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~NativePercentBarrierTests|FullyQualifiedName~DragonsongAudioMotionTests|FullyQualifiedName~DragonsongPhaseEndingTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~BgmPlaybackReadbackTests|FullyQualifiedName~OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots|FullyQualifiedName~AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext|FullyQualifiedName~JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot|FullyQualifiedName~FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses|FullyQualifiedName~RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|FullyQualifiedName~EquippedKitWeaponUsesOneClockAndDebitsOnlyItsCurrentOriginal|FullyQualifiedName~EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss|FullyQualifiedName~CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime|FullyQualifiedName~EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss|FullyQualifiedName~AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments|FullyQualifiedName~SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps|FullyQualifiedName~EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton|FullyQualifiedName~EquippedDancerCompletesPresentedStepsAndHitsBothOriginals|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle|FullyQualifiedName~SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah|FullyQualifiedName~BothCrystallizeWingsConsumeBarriersAndHealthAtImpact|FullyQualifiedName~HallowedWingsHitsOnlyItsHalfAfterTheTankDrag|FullyQualifiedName~SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn|FullyQualifiedName~BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~ManualDragoonSurvivesCrystalRays|FullyQualifiedName~EdenBoundaryChecksDancersClientContact|FullyQualifiedName~AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps|FullyQualifiedName~BlastburnEndsTheApproachWhenItDisplacesThePlayer|FullyQualifiedName~AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet`
- **F4** `FullyQualifiedName~FruNonDefaultJobsAndMechanicsRegressionTests|FullyQualifiedName~FruPresentationTests`
- **F5** `FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F6** `FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F7** `FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F8** `FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F9** `FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F10** `FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F11** `FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F12** `FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F13** `FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F14** `FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F15** `FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F16** `FullyQualifiedName~DsrSelfBlackestNight|FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F17** `FullyQualifiedName~P7ScholarUsesTheGap|FullyQualifiedName~P5ScholarWeavesChain|FullyQualifiedName~P1AssizeUsesItsExpiring|FullyQualifiedName~P1BurstWeaveRescues|FullyQualifiedName~DsrSelfBlackestNight|FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F18** `FullyQualifiedName~FusionPlayerArrives|FullyQualifiedName~P7ScholarUsesTheGap|FullyQualifiedName~P5ScholarWeavesChain|FullyQualifiedName~P1AssizeUsesItsExpiring|FullyQualifiedName~P1BurstWeaveRescues|FullyQualifiedName~DsrSelfBlackestNight|FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F19** `FullyQualifiedName~FusionPlayerArrives`
- **F20** `FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~FusionPlayerArrives`
- **F21** `FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravel|FullyQualifiedName~FusionPlayerArrives|FullyQualifiedName~P7ScholarUsesTheGap|FullyQualifiedName~P5ScholarWeavesChain|FullyQualifiedName~P1AssizeUsesItsExpiring|FullyQualifiedName~P1BurstWeaveRescues|FullyQualifiedName~DsrSelfBlackestNight|FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F22** `FullyQualifiedName~MeteorCastersLeaveTheBardsFlank|FullyQualifiedName~BardFinishesItsOwnMeteorFlank|FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~FusionPlayerArrives`
- **F23** `FullyQualifiedName~DragonsongP5ProgressionTests|FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravel|FullyQualifiedName~FusionPlayerArrives|FullyQualifiedName~P7ScholarUsesTheGap|FullyQualifiedName~P5ScholarWeavesChain|FullyQualifiedName~P1AssizeUsesItsExpiring|FullyQualifiedName~P1BurstWeaveRescues|FullyQualifiedName~DsrSelfBlackestNight|FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F24** `FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~NpcControlServiceTests|FullyQualifiedName~PracticeDamageMeterTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~FruJointEntryTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~TataruPartyAppearanceTests|FullyQualifiedName~CombatNpcRangeTests|FullyQualifiedName~PaladinDarkKnightHeelsReserve|FullyQualifiedName~P1SecondAssizeCanPrecedeSlash|FullyQualifiedName~MeteorCastersLeaveTheBardsFlank|FullyQualifiedName~BardFinishesItsOwnMeteorFlank|FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~FusionPlayerArrives`
- **F25** `FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~NpcControlServiceTests|FullyQualifiedName~PracticeDamageMeterTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~FruJointEntryTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~TataruPartyAppearanceTests|FullyQualifiedName~CombatNpcRangeTests|FullyQualifiedName~PaladinDarkKnightHeelsReserve|FullyQualifiedName~P1SecondAssizeCanPrecedeSlash|FullyQualifiedName~DragonsongP5ProgressionTests|FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravel|FullyQualifiedName~FusionPlayerArrives|FullyQualifiedName~P7ScholarUsesTheGap|FullyQualifiedName~P5ScholarWeavesChain|FullyQualifiedName~P1AssizeUsesItsExpiring|FullyQualifiedName~P1BurstWeaveRescues|FullyQualifiedName~DsrSelfBlackestNight|FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F26** `FullyQualifiedName~DragoonSixtySecondCooldownsDoNotSkipP1OneMinuteBurstAndKitActionsFeedDancerEsprit|FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~NpcControlServiceTests|FullyQualifiedName~PracticeDamageMeterTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~FruJointEntryTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~TataruPartyAppearanceTests|FullyQualifiedName~CombatNpcRangeTests|FullyQualifiedName~PaladinDarkKnightHeelsReserve|FullyQualifiedName~P1SecondAssizeCanPrecedeSlash|FullyQualifiedName~MeteorCastersLeaveTheBardsFlank|FullyQualifiedName~BardFinishesItsOwnMeteorFlank|FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~FusionPlayerArrives`
- **F27** `FullyQualifiedName~DragoonSixtySecondCooldownsDoNotSkipP1OneMinuteBurstAndKitActionsFeedDancerEsprit|FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~NpcControlServiceTests|FullyQualifiedName~PracticeDamageMeterTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~FruJointEntryTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~TataruPartyAppearanceTests|FullyQualifiedName~CombatNpcRangeTests|FullyQualifiedName~PaladinDarkKnightHeelsReserve|FullyQualifiedName~P1SecondAssizeCanPrecedeSlash|FullyQualifiedName~MeteorCastersLeaveTheBardsFlank|FullyQualifiedName~BardFinishesItsOwnMeteorFlank|FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~FusionPlayerArrives`
- **F28** `FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~NpcControlServiceTests|FullyQualifiedName~PracticeDamageMeterTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~FruJointEntryTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~TataruPartyAppearanceTests|FullyQualifiedName~CombatNpcRangeTests|FullyQualifiedName~PaladinDarkKnightHeelsReserve|FullyQualifiedName~P1SecondAssizeCanPrecedeSlash|FullyQualifiedName~DragonsongP5ProgressionTests|FullyQualifiedName~TowerBlastburnForecast|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravel|FullyQualifiedName~FusionPlayerArrives|FullyQualifiedName~P7ScholarUsesTheGap|FullyQualifiedName~P5ScholarWeavesChain|FullyQualifiedName~P1AssizeUsesItsExpiring|FullyQualifiedName~P1BurstWeaveRescues|FullyQualifiedName~DsrSelfBlackestNight|FullyQualifiedName~RescueMedicaUses|FullyQualifiedName~ContinuousRescueWithBenediction|FullyQualifiedName~ObservedRescueRaidwide|FullyQualifiedName~RescueAllyBelow|FullyQualifiedName~CriticalRescueAlly|FullyQualifiedName~NpcBlackMagePlacesLeyLines|FullyQualifiedName~PandoraHealerCastAccounts|FullyQualifiedName~PlumeBaitCanDefend|FullyQualifiedName~AkhMornTankRecoveryUsesBenediction|FullyQualifiedName~P1PaladinRampart|FullyQualifiedName~P5AfterMeteors|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~LocalVictoryReturnTests|FullyQualifiedName~P1FullHealthStillUsesExpiringTemperance|FullyQualifiedName~P1BellCanUseTheRemainingWeave|FullyQualifiedName~DragonsongP1ReferenceAxisTests|FullyQualifiedName~PandoraCarryUsesBothOriginals|FullyQualifiedName~ReturningCasterHasTime|FullyQualifiedName~FruApocalypseWindTests|FullyQualifiedName~DragonsongP1IncomingTests|FullyQualifiedName~DragonsongP6Plume|FullyQualifiedName~DragonsongP1ClockEntryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~IceKeepsGaia|FullyQualifiedName~IceClosesTheDark|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~CombatAutomaticInputTests|FullyQualifiedName~ASecondArenaCanUseTheSameBurstClock|FullyQualifiedName~ReplacedMeleeAndHealerSeats|FullyQualifiedName~TargetedGapClosersAreBlockedForStationary`
- **F29** `FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~P1ActualFormationSevenNpcBudget|FullyQualifiedName~P1Preparation|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~DragonsongP1ReferenceAxisTests`
- **F30** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations`
- **F31** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~FruDragoonAiPlanningTests|FullyQualifiedName~DragonsongP1SageSupportTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~ManualSeatReplayTests|FullyQualifiedName~DragonsongP1PrisonGatherTests|FullyQualifiedName~ProtocolTests.EveryMessageForm|FullyQualifiedName~CombatDragonsong90ActionPolicyTests|FullyQualifiedName~RoomPrivacyTests`
- **F32** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~FruDragoonAiPlanningTests|FullyQualifiedName~DragonsongP1SageSupportTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~ManualSeatReplayTests|FullyQualifiedName~DragonsongP1PrisonGatherTests|FullyQualifiedName~ProtocolTests.EveryMessageForm|FullyQualifiedName~CombatDragonsong90ActionPolicyTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~CombatHealerBarrierTests|FullyQualifiedName~EightSeatRoomSyncTests|FullyQualifiedName~PrisonRecovery`
- **F33** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~FruDragoonAiPlanningTests|FullyQualifiedName~DragonsongP1SageSupportTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~ManualSeatReplayTests|FullyQualifiedName~DragonsongP1PrisonGatherTests|FullyQualifiedName~ProtocolTests.EveryMessageForm|FullyQualifiedName~CombatDragonsong90ActionPolicyTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~CombatHealerBarrierTests|FullyQualifiedName~EightSeatRoomSyncTests|FullyQualifiedName~PrisonRecovery|FullyQualifiedName~CombatComboHealingTests|FullyQualifiedName~Pandora|FullyQualifiedName~FruBard|FullyQualifiedName~SeatDispatch|FullyQualifiedName~FruJoint|FullyQualifiedName~StagePracticeStartsWithTheRecommendedRosterAndRestartsAtTheSelectedStage|FullyQualifiedName~DevelopmentConsoleStartsAndRestartsTheRecommendedPartyAtPreparation`
- **F34** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~FruDragoonAiPlanningTests|FullyQualifiedName~DragonsongP1SageSupportTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~ManualSeatReplayTests|FullyQualifiedName~DragonsongP1PrisonGatherTests|FullyQualifiedName~ProtocolTests.EveryMessageForm|FullyQualifiedName~CombatDragonsong90ActionPolicyTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~CombatHealerBarrierTests|FullyQualifiedName~EightSeatRoomSyncTests|FullyQualifiedName~PrisonRecovery|FullyQualifiedName~CombatComboHealingTests|FullyQualifiedName~Pandora|FullyQualifiedName~FruBard|FullyQualifiedName~SeatDispatch|FullyQualifiedName~FruJoint|FullyQualifiedName~StagePracticeStartsWithTheRecommendedRosterAndRestartsAtTheSelectedStage|FullyQualifiedName~DevelopmentConsoleStartsAndRestartsTheRecommendedPartyAtPreparation|FullyQualifiedName~DsrDragoon|FullyQualifiedName~DragonsongP7AssizeTests|FullyQualifiedName~DragonsongSamurai|FullyQualifiedName~EightSeatRoomRecoveryTests|FullyQualifiedName~FruDragoonLandingTests|FullyQualifiedName~FruNinjaBurstTests|TestCategory=PriorityExactKey|FullyQualifiedName~ThordanRedMageOpening|FullyQualifiedName~ThordanCarriedDualcast|FullyQualifiedName~P2PictomancerPrecasts|FullyQualifiedName~ThordanPrecastWithCarriedFirestarter|FullyQualifiedName~OpeningPrecastProtectsThePull|FullyQualifiedName~FusionPlaysSynchronizedNativeTracks|FullyQualifiedName~FusionRetryCannotOverlapPandoraCombat|FullyQualifiedName~RestartCancelsPendingFusionCues|FullyQualifiedName~FruSupportSchedulingTests|FullyQualifiedName~ScholarSoilTiming`
- **F35** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~FruDragoonAiPlanningTests|FullyQualifiedName~DragonsongP1SageSupportTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~ManualSeatReplayTests|FullyQualifiedName~DragonsongP1PrisonGatherTests|FullyQualifiedName~ProtocolTests.EveryMessageForm|FullyQualifiedName~CombatDragonsong90ActionPolicyTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~CombatHealerBarrierTests|FullyQualifiedName~EightSeatRoomSyncTests|FullyQualifiedName~PrisonRecovery|FullyQualifiedName~CombatComboHealingTests|FullyQualifiedName~Pandora|FullyQualifiedName~FruBard|FullyQualifiedName~SeatDispatch|FullyQualifiedName~FruJoint|FullyQualifiedName~StagePracticeStartsWithTheRecommendedRosterAndRestartsAtTheSelectedStage|FullyQualifiedName~DevelopmentConsoleStartsAndRestartsTheRecommendedPartyAtPreparation|FullyQualifiedName~DsrDragoon|FullyQualifiedName~DragonsongP7AssizeTests|FullyQualifiedName~DragonsongSamurai|FullyQualifiedName~EightSeatRoomRecoveryTests|FullyQualifiedName~FruDragoonLandingTests|FullyQualifiedName~FruNinjaBurstTests|TestCategory=PriorityExactKey|FullyQualifiedName~ThordanRedMageOpening|FullyQualifiedName~ThordanCarriedDualcast|FullyQualifiedName~P2PictomancerPrecasts|FullyQualifiedName~ThordanPrecastWithCarriedFirestarter|FullyQualifiedName~OpeningPrecastProtectsThePull|FullyQualifiedName~FusionPlaysSynchronizedNativeTracks|FullyQualifiedName~FusionRetryCannotOverlapPandoraCombat|FullyQualifiedName~RestartCancelsPendingFusionCues|FullyQualifiedName~FruSupportSchedulingTests|FullyQualifiedName~ScholarSoilTiming|FullyQualifiedName~RoomLobbyViewTests|FullyQualifiedName~SeatDispatchHostReuse|FullyQualifiedName~LobbyPrivacyAndReadiness45Tests|FullyQualifiedName~DragoonBattleLitanyTests|FullyQualifiedName~DragoonModelSettlesOneLitanyAcrossJobAndObservedPartyEffects|FullyQualifiedName~EdenDragoonGcdDiagnosticsTests|FullyQualifiedName~DragonsongSourcePlannedActionsTests.P1SupportWindow|FullyQualifiedName~HostRoomTests|FullyQualifiedName~PeerParityTests|FullyQualifiedName~SessionStreamTests|FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~RelayLoopbackTests|FullyQualifiedName~EightSeatRoom`
- **F36** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~FruDragoonAiPlanningTests|FullyQualifiedName~DragonsongP1SageSupportTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~ManualSeatReplayTests|FullyQualifiedName~DragonsongP1PrisonGatherTests|FullyQualifiedName~ProtocolTests.EveryMessageForm|FullyQualifiedName~CombatDragonsong90ActionPolicyTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~CombatHealerBarrierTests|FullyQualifiedName~EightSeatRoomSyncTests|FullyQualifiedName~PrisonRecovery|FullyQualifiedName~CombatComboHealingTests|FullyQualifiedName~Pandora|FullyQualifiedName~FruBard|FullyQualifiedName~SeatDispatch|FullyQualifiedName~FruJoint|FullyQualifiedName~StagePracticeStartsWithTheRecommendedRosterAndRestartsAtTheSelectedStage|FullyQualifiedName~DevelopmentConsoleStartsAndRestartsTheRecommendedPartyAtPreparation|FullyQualifiedName~DsrDragoon|FullyQualifiedName~DragonsongP7AssizeTests|FullyQualifiedName~DragonsongSamurai|FullyQualifiedName~EightSeatRoomRecoveryTests|FullyQualifiedName~FruDragoonLandingTests|FullyQualifiedName~FruNinjaBurstTests|TestCategory=PriorityExactKey|FullyQualifiedName~ThordanRedMageOpening|FullyQualifiedName~ThordanCarriedDualcast|FullyQualifiedName~P2PictomancerPrecasts|FullyQualifiedName~ThordanPrecastWithCarriedFirestarter|FullyQualifiedName~OpeningPrecastProtectsThePull|FullyQualifiedName~FusionPlaysSynchronizedNativeTracks|FullyQualifiedName~FusionRetryCannotOverlapPandoraCombat|FullyQualifiedName~RestartCancelsPendingFusionCues|FullyQualifiedName~FruSupportSchedulingTests|FullyQualifiedName~ScholarSoilTiming|FullyQualifiedName~RoomLobbyViewTests|FullyQualifiedName~SeatDispatchHostReuse|FullyQualifiedName~LobbyPrivacyAndReadiness45Tests|FullyQualifiedName~DragoonBattleLitanyTests|FullyQualifiedName~DragoonModelSettlesOneLitanyAcrossJobAndObservedPartyEffects|FullyQualifiedName~EdenDragoonGcdDiagnosticsTests|FullyQualifiedName~DragonsongSourcePlannedActionsTests.P1SupportWindow|FullyQualifiedName~HostRoomTests|FullyQualifiedName~PeerParityTests|FullyQualifiedName~SessionStreamTests|FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~RelayLoopbackTests|FullyQualifiedName~EightSeatRoom|FullyQualifiedName~P1BenedictionPriority|FullyQualifiedName~FruDragoonSwingOrderTests|FullyQualifiedName~P1ExecutionSupport|FullyQualifiedName~EdenDragoonHighJumpTests|FullyQualifiedName~FruSupportWindowsTests|TestCategory=JobStateProjection`
- **F37** `FullyQualifiedName~LiveSeatAiTests|FullyQualifiedName~FruDragoonSwingOrderTests|FullyQualifiedName~EightSeatRoom|FullyQualifiedName~RoomLobbyViewTests|FullyQualifiedName~SeatRotation|FullyQualifiedName~SeatDispatch|FullyQualifiedName~FruPandoraSupportTests|FullyQualifiedName~DsrTowerShieldAbsorptionTests|FullyQualifiedName~LiveSeatCombatBehaviorTests|FullyQualifiedName~SeatNinjaOffload|FullyQualifiedName~FruDragoonContinuousSwingTests|FullyQualifiedName~FruSupportImpactTests|FullyQualifiedName~FruPandoraLimitBreakTests|FullyQualifiedName~Brightwing4025|FullyQualifiedName~BrightwingHelperUsesOnlyConfirmedPrisonFeint|FullyQualifiedName~DragonsongP1PrisonRecoveryTests|FullyQualifiedName~DragonsongLiveFormationTests|FullyQualifiedName~StreamEncodingReuseTests|FullyQualifiedName~SessionStreamTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~CombatNpcRangeTests|FullyQualifiedName~CombatJobModelBridgeTests.Priority`
- **F38** `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~DragonsongP1ReferenceMovementTests|FullyQualifiedName~DelegatedManual|FullyQualifiedName~DragoonConfirmsCombo|FullyQualifiedName~PrisonOrdinaryHits|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~FruDragoonPlayerTests|FullyQualifiedName~FruScholarFairyTests|FullyQualifiedName~TrainingPlayerCombatTests|FullyQualifiedName~TrainingNumericalTests|FullyQualifiedName~SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations|FullyQualifiedName~FruDragoonAiPlanningTests|FullyQualifiedName~DragonsongP1SageSupportTests|FullyQualifiedName~FruUsurperBurstTests|FullyQualifiedName~ManualSeatReplayTests|FullyQualifiedName~DragonsongP1PrisonGatherTests|FullyQualifiedName~ProtocolTests.EveryMessageForm|FullyQualifiedName~CombatDragonsong90ActionPolicyTests|FullyQualifiedName~RoomPrivacyTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~CombatHealerBarrierTests|FullyQualifiedName~EightSeatRoomSyncTests|FullyQualifiedName~PrisonRecovery|FullyQualifiedName~CombatComboHealingTests|FullyQualifiedName~Pandora|FullyQualifiedName~FruBard|FullyQualifiedName~FruJoint|FullyQualifiedName~StagePracticeStartsWithTheRecommendedRosterAndRestartsAtTheSelectedStage|FullyQualifiedName~DevelopmentConsoleStartsAndRestartsTheRecommendedPartyAtPreparation|FullyQualifiedName~DsrDragoon|FullyQualifiedName~DragonsongP7AssizeTests|FullyQualifiedName~DragonsongSamurai|FullyQualifiedName~EightSeatRoomRecoveryTests|FullyQualifiedName~FruDragoonLandingTests|FullyQualifiedName~FruNinjaBurstTests|TestCategory=PriorityExactKey|FullyQualifiedName~ThordanRedMageOpening|FullyQualifiedName~ThordanCarriedDualcast|FullyQualifiedName~P2PictomancerPrecasts|FullyQualifiedName~ThordanPrecastWithCarriedFirestarter|FullyQualifiedName~OpeningPrecastProtectsThePull|FullyQualifiedName~FusionPlaysSynchronizedNativeTracks|FullyQualifiedName~FusionRetryCannotOverlapPandoraCombat|FullyQualifiedName~RestartCancelsPendingFusionCues|FullyQualifiedName~FruSupportSchedulingTests|FullyQualifiedName~ScholarSoilTiming|FullyQualifiedName~SeatDispatchHostReuse|FullyQualifiedName~LobbyPrivacyAndReadiness45Tests|FullyQualifiedName~DragoonBattleLitanyTests|FullyQualifiedName~DragoonModelSettlesOneLitanyAcrossJobAndObservedPartyEffects|FullyQualifiedName~EdenDragoonGcdDiagnosticsTests|FullyQualifiedName~DragonsongSourcePlannedActionsTests.P1SupportWindow|FullyQualifiedName~HostRoomTests|FullyQualifiedName~PeerParityTests|FullyQualifiedName~RoomOverlayTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~RelayLoopbackTests|FullyQualifiedName~P1BenedictionPriority|FullyQualifiedName~P1ExecutionSupport|FullyQualifiedName~EdenDragoonHighJumpTests|FullyQualifiedName~FruSupportWindowsTests|TestCategory=JobStateProjection`

---

## Historical checkpoint [DEPRECATED] for current acceptance

## 1. Dragonsong's Reprise (`DSR`) P7 `Akh Morn's Edge` / `Gigaflare's Edge` / `Trinity` Full-Phase Mitigation & Scholar `Sacred Soil` Fix, Stage-Switch (`切阶段`) Player Skill & `PlayerAi` Reset Fix, and `v0.8.12.0` Release (`2026-12-14` JST)

**BUILT / FULL CORE, PROTOCOL, RELAY & PRESENTATION REGRESSION VERIFIED / DEPLOYED TO BUILDS & PRACTICECLIENT (`v0.8.12.0`)**

### Scope, modifications and distribution

Resolves the two in-game progression blockers reported on reaching Dragonsong's Reprise (`绝龙诗`, DSR) P7 — repeated tank-tower wipes during `Akh Morn's Edge` (`死亡轮回剑`) and complete loss of player skill effect settlement & `PlayerAi` after switching stages (`切阶段` / `Jump` / `Restart`) in `塔塔露帮手`:

- **DSR P7 Full-Phase `Akh Morn's Edge` (`5 / 6 / 7` hits), `Gigaflare's Edge` & `Trinity` Tank/Party Survival (`Native/Runtime/AnoMech/Scenarios/Dragonsong/P7DragonKing/DragonsongP7Scenario.cs`, `DragonsongFight.cs`, `DragonsongFight.Plan.cs`, `Control/ClientCombatJobModels.cs`, `Control/ClientCombatPlayerPlannedSupport.cs`)**:
  - **Root causes fixed**:
    1. `DragonsongP7Scenario` previously spent both tanks' `Major` (`30%`, `15s`) at `TrinityA[0] - 4s` (`15.03s -> 30.03s`, expiring `2.3s` before `Akh Morn's Edge` Hit 1 at `32.34s`) and scheduled zero personal tank cooldowns, boss debuffs, or healer single-target mitigations across all three `Akh Morn's Edge` sets (`340k / 408k / 476k` unmitigated damage per tank; `ReferenceRecipients = 2`, so one tank falling immediately caused a `~137k` solo tick on the partner and an `an Akh Morn's Edge tower was left empty` raid wipe).
    2. `DragonsongP7Scenario` never called `DragonsongFight.ReserveSoil` for `Akh Morn's Edge` or `Gigaflare 1`, and `Raidwides["P7"][28054]` dispatched an already-expired instant-cast `HealerField` (`now - 0.7f`), causing Scholar (`ClassJob == 28`) to spend all 3 Aetherflow stacks on `Energy Drain` / opportunistic heals (`source refused 188: not ready`). In addition, `TryLilySpend` dumped all 3 White Mage Lilies onto uninjured party members at `0.5s..5.3s` before `Gigaflare 1`, and `TryPrepareRaidwideRecovery` (`splitParty: false`) blocked Scholar's `Succor` (`186`) via `observedGroupRecovery` during `Gigaflare`.
    3. `Trinity(float hitAt)` announced `TrinityTankImpactAt` only `3.0s` before impact (`< 2.98s` `Cure II`/`Adloquium` budget whenever a healer was mid-GCD), and `ClientCombatJobModels` had no reactive `AkhMornTankWindow` healing or invulnerability-hold awareness (`Holmgang` at `1` HP pulled heals away from the non-invulnerable partner tank).
  - **Fix**:
    - Added `PlanCycleTrinitySupport` (`20s` `Rampart` at `17.83s` covering both `TrinityA` and all 5 hits of `Akh Morn 1`, returning before `Akh Morn 2`), `PlanAkhMornDefense` across Cycles `0 / 1 / 2` (`60s` `Reprisal` tank rotation covering all 5 major P7 mechanics, `Addle`/`Feint`/`Illumination`/`RangedParty`, `Major` `30%` + `Short` in Cycles 0 & 2, `MainTank` `Invulnerability` + cross-tank `TankCover` + post-6th-hit `ThrillOfBattle`/`Equilibrium` + `OffTank` `Rampart`/`Bulwark`/`Short` + focused `Aquaveil`/`Protraction`/`Divine Benison` in Cycle 1), and `PlanPostAkhMornTrinitySupport` + `5.0s` `TrinityTankImpactAt` pre-heal lead (`22%` MaxHP single-strike margin).
    - Reserved Scholar Aetherflow across all 5 P7 `Sacred Soil` (`188`) placements (`Akh Morn 1`, `Gigaflare 1`, `Akh Morn 2`, `Gigaflare 2`, `Akh Morn 3`) in `DragonsongP7Scenario`, `HoldsFinalSoilStack` (including `p7ReservedSoil` guards on `Indomitability`/`Lustrate`/`Excogitation`), and `HoldPlayerPlannedResource`; preserved 2 WHM Lilies before `Gigaflare 1` (`LogTime < 67f`); enabled `observedGroupRecovery` (`splitParty: flare`) on `Gigaflare`; and added `TryPrepareAkhMornTankRecovery` (`Seraph`/`Consolation` weaving, `ProtectedByInvulnerability` priority hold during `Holmgang`, pre-cast tank topping/shielding while `windowRemaining > 2.8f`, emergency `Benediction`, and 3-man tower group recovery).
- **Console Stage-Switch (`切阶段` / `Jump` & `Restart`) Player Skill Settlement, `PlayerAi` Clock & Vitals Fix (`Native/Runtime/AnoMech/Control/ClientCombatPlayerAi.cs`, `ClientCombatPlayerModels.cs`, `Core/SimObjects/SimPlayer.cs`, `SimCharacter.cs`, `Core/Native/Implementations/BattleCharaProxy.cs`, `Scenarios/Fru/Encounter/FruPartyCombat.cs`)**:
  - **Root causes fixed**:
    1. `ClientCombatRuntime.playerAiInput` (`CombatAutomaticInput` -> `CombatInputDecisionClock.nextDecision`) was never reset in `ClearPlayerModel()`. After advancing a pull to `t = 272.5s` and clicking `切阶段` (`Jump`, which resets `world.Events.Elapsed` to `0.0s`), `now + 1e-4f < nextDecision` (`0.1f < 272.6f`) returned `false` on every frame for `272.6s`, paralyzing `PlayerAi` (and silencing `DiagnosePlayerAiIdle` via stale `playerAiIdleLoggedAt`). Stale `playerPlannedSupportInputs` / `playerP1SupportInputs` also persisted across runs.
    2. Because `PlayerAi` did not initialize `25798` (`Summon Carbuncle`) in the fresh stage's `playerModel`, pressing `7427` (`Summon Bahamut`, accepted natively via Inn Carbuncle) caused `!playerModel.Press(...)` in `BeginPlayerModelInput` to permanently latch `playerModelFailure`, discarding every subsequent player skill with zero damage/effect.
    3. `SimPlayer.Despawn()` previously called `Revive()`, which returned early when `!Dead`, leaving mid-pull damaged HP and spent MP unrestored across stage switches and preventing `Health == MaxHealth` encounter MaxHP synchronization; teardown MaxHP restoration also gated on `world.Party.Player` after `Party.Despawn()` cleared it.
  - **Fix**: Added `ResetPlayerAiRunState()` invoked from `ClearPlayerModel()` and `ClearPlayerAi()` (resetting `playerAiInput`, `playerPlannedSupportInputs`, `playerP1SupportInputs`, and all per-run sequence/idle trackers, plus clearing `incomingModelWorldTimes` in `ClearModels()`); updated `BeginPlayerModelInput` to decline unready `!playerModel.Press(...)` requests into `declinedHostileInputs` + `synchronize()` without latching `playerModelFailure` (matching FRU `FruPartyCombat.AcceptPlayer`); updated `SimPlayer.Despawn()` to call `ClearRunState()` so full HP/MP restore on every mid-pull or post-wipe stage switch; and fixed DSR/FRU teardown `EncounterMaxHealth` restoration order.
- **Regression Suite (`Native/Runtime/tests/AnoMech.Tests/Scenarios/Dragonsong/DragonsongP7AndStageJumpTests.cs`)**:
  - Added 7 deterministic tests covering unprotected (`GodMode = false`) 201-second 8-man DSR P7 completion across multiple seeds and P6 Paladin invulnerability cooldown carry-over (`0` deaths, `>= 4` `Sacred Soil` placements), `TryPrepareAkhMornTankRecovery` emergency `Benediction` & reserved Aetherflow preservation, mid-pull & post-wipe stage-jump `playerAiInput` clock/queue/vital restoration, and declined out-of-order Summoner input recovery.

Console revision `639328513793115131` supersedes `639328414794957690` (legacy carrier revision `639328513793115130`), plugin version `0.8.12.0`, plugin build ID `bf4ffafc-99b9-4fd3-b5fb-ba09f0dd657f`, frozen archive `F:\MoniqiBuilds\DsrP7AndStageJumpFix20261214-v0812`. Deployed and verified byte-for-byte in `E:\moniqi\Builds` and `%USERPROFILE%\AppData\Local\Moniqi\Console\PracticeClient\installedPlugins\Moniqi.Practice\0.8.12.0` (with unlocked hot-reload sync across active version directories).

### Frozen serial verification (`1,036` passed, `0` failed, `0` skipped)

All suites executed sequentially (`NUnit.NumberOfTestWorkers=0`, at most one `testhost` at a time, read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`) against the frozen `v0.8.12.0` binaries (`F:\MoniqiBuilds\DsrP7AndStageJumpFix20261214-v0812`), followed by a post-test manifest and binary audit confirming zero source or binary drift (`source-manifest.json` `3,105` entries; documentation edits follow that check):

- `update-check` (`39 passed, 0 failed, 0 skipped`) `Tools/verify-practice-update-check.ps1` · `D612D36AF4C3A7B6D4A12F0B911B1A9D8A5377876CFF95A0AD0CD1C0D9B3974F`
- `act-overlays` (`32 passed, 0 failed, 0 skipped`) `node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` · `36BAA2B8B46EA73026660143759A6B1FADFB84FD3A4DB225A8357343E91F3F64`
- `client` (`68 passed, 0 failed, 0 skipped`) `ControlClientTests.exe` (unfiltered) · `4BC7B4239B9EFB0F367161AA5A1366606361E9508900D072D43DC99822B6D162`
- `bridge` (`121 passed, 0 failed, 0 skipped`) `Unfiltered` (`ControlBridgeTests.dll`) · `1F836F965D1C1036C4C56753B05171A4C353D7B83899FA640007419CD14209EE`
- `relay` (`67 passed, 0 failed, 0 skipped`) `Unfiltered` (`AnoMech.Relay.Tests.dll`) · `24A890D09ACAAB100D41D177F1CF762B13C4CB81359E2C95C595C6E91A23FD89`
- `features` (`177 passed, 0 failed, 0 skipped`) `FullyQualifiedName~DragonsongP7AndStageJumpTests|FullyQualifiedName~DragonsongP2StrengthOfTheWardScenarioTests|FullyQualifiedName~OpeningCountdownWithLiveGaugeReadbackCastsAcrossPartyAndDisposesCleanly|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~SummonerPetSmallScaleTests|FullyQualifiedName~DragonsongP3DrakeLifecycleTests|FullyQualifiedName~DragonsongConsoleFlowTests|FullyQualifiedName~EarnedPhaseRestoresAsPracticeWithItsSavedSeedAcrossConsoleInstances|FullyQualifiedName~DragonsongPresentationTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~NpcLimitBreakAllyTests|FullyQualifiedName~NpcLimitBreakLifecycleTests|FullyQualifiedName~DragonsongP6AbsorptionPresentationTests|FullyQualifiedName~DragonsongSpeechTests|FullyQualifiedName~DragonsongPhaseEndingTests` · `825D83CCCAC1224C9C43FBDF10CA6667EAC50BE0AA2891941CD6FD6B2C6D6CE8`
- `encounter-core` (`532 passed, 0 failed, 0 skipped`) `Tools/encounter-validation/test-encounter-core.ps1` (`filter.txt` `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`, `regression.json` `A2E2DD8833E54D9701FA523E8A76F587E3A4A699EB707550332E6975ED1A846E`) · `BDA2FE5981A9265D7E0CF9EF22E961AE0AD14630A7EDC4880290417427797972`

### Frozen SHA-256 inventory (`F:\MoniqiBuilds\DsrP7AndStageJumpFix20261214-v0812`)

| Frozen artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` (`3,105` entries) | `1448024FBD13DB54774669A0E944EAE1AFCF5AECB9BE09306C6EAD892E904062` |
| `frozen-binaries.json` | `371A0889B9904671215555F7B7ADFD0AE0FF41DEEDEA2D18FA688195B044D956` |
| `Moniqi.Practice.dll` (`0.8.12.0`) | `0DCF17FC15D3045B463C96B41A9AC62601D48467EEB0DC5152F4528708C83639` |
| `AnoMech.Relay.dll` | `B329FDADB3313A4196D9327F33ED11657B6E7076159E3E9D9F8B0F9C2ABBA550` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `984F985DEF8D6D389D19358CB838B47A2F3DBEAF35B0E78542743BDA713C319E` |
| `dist/Moniqi.Practice-legacy-console.zip` | `0B76278982BBC674D183CE258DE3130A379252E8BB56223AF9AEEDAC536896DB` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `858886DB7E3AADF3F91010BBC0215975ED2071C7DEA9A8340D674F7CFA8FAACC` |
| `dist/Moniqi-Practice-Windows.zip` | `B055BC1EA7EB268766F31F2CB349C63A5AA18FCAEEFA47EB6E77B248FC219958` |
| `dist/practice-updates/2026.11.25.0000.0000.json` | `9AE65D12A4C35CC053662016459831C334C2CA55230180597E62D975109DD94D` |
| `test-hosts/anomech-tests/AnoMech.Tests.dll` | `9BC20C28164F675C5DC313EDD5D139BD259568B59334B450377C014D8EB75325` |
| `test-hosts/bridge-tests/ControlBridgeTests.dll` | `46686FC688CF2B19086E5725F018B58AFE152C2560EB495E792694ACFEA12AAC` |
| `test-hosts/client-tests/ControlClientTests.exe` | `8B10ACF6A810008AC8A54CDF40221616677046B53A6A56EE857A1BDA00CF0F74` |
| `test-hosts/relay-tests/AnoMech.Relay.Tests.dll` | `A27E2C72A862D80BFFE8C6B6D928487BDF9FD548BD2BA720EA17C171DFBE3EA6` |

---

## 1W. Dragonsong's Reprise (`DSR`) P2 `Ascalon's Mercy Concealed` Lethal Punishment & CN Mogu Stack-Bait/Sidestep AI Fix, Hot-Reload Boot-Folder Sync, and `v0.8.11.0` Release (`2026-12-14` JST, SUPERSEDED BY `v0.8.12.0`)

**BUILT / FULL CORE, PROTOCOL, RELAY & PRESENTATION REGRESSION VERIFIED / DEPLOYED TO BUILDS & PRACTICECLIENT (`v0.8.11.0`)**

### Scope, modifications and distribution

Resolves both defects in Dragonsong's Reprise (`绝龙诗`) P2 `Ascalon's Mercy Concealed` (`阿斯卡隆之仁·隐秘`, boss cast `25544` -> 8x helper `30°` baited ground cone `25545`) during `Strength of the Ward` (`苍穹之阵：力量`), and adds automatic unlocked binary syncing across older Dalamud boot folders in `EnvironmentInstaller.InstallPlugin`:

- **DSR P2 `Ascalon's Mercy Concealed` (`25545`) Lethal Failure Resolution (`Native/Runtime/AnoMech/Scenarios/Dragonsong/DragonsongActions.cs`)**:
  - **Root cause fixed (`0` real HP lost on single-cone hits)**: Unlike P5's unavoidable instant protean `Ascalon's Mercy Revealed` (`25547`, `Cast100ms = 0`, `~20,510` damage in `DragonsongNumbers.Data.cs`), P2's `Ascalon's Mercy Concealed` (`25545`, `Cast100ms = 15`) is an avoidable `1.5s` delayed baited ground cone that hits `0` players in clean FFLogs clears and therefore has no `DragonsongNumbers` table entry. Because `AscalonsMercyConcealedAoe` was previously defined with `[Damage(VulnToMagic), MagicVuln]` (`Severity.Normal`), single-cone hits fell through `EnemyActionEffect.cs` with `cause == null && number == null`, displaying `40,000` fake flytext while deducting `0` actual HP and failing to trigger death/mistake reporting.
  - **Fix**: Updated `AscalonsMercyConcealedAoe` (`25545`) to `Effects = [Damage(Lethal)]` with `DeathExplanation = "caught in an Ascalon's Mercy Concealed cone"`, matching `SpiralThrust`, `HeavyImpactFirst` / `HeavyImpactRings`, `DimensionalCollapseAoe`, and all other avoidable DSR AoEs (`120,000` lethal hit, killing immediately when `GodMode == false` and recording a prevented fatal mistake when `GodMode == true`).
- **DSR P2 `Strength of the Ward` CN Mogu (`国服 · 莫古力`) Stack-Bait & Sidestep Dodge (`Native/Runtime/AnoMech/Scenarios/Dragonsong/P2StrengthOfTheWard/DragonsongP2StrengthOfTheWardMoguAi.cs`, `tests/AnoMech.Tests/Scenarios/Dragonsong/DragonsongP2StrengthOfTheWardScenarioTests.cs`)**:
  - **Root cause fixed (8-way `102°` cone wall & missing post-snapshot dodge)**: Previously, `DragonsongP2StrengthOfTheWardMoguAi` fanned each 4-player half out to `GapBearing + [-36°, -12°, +12°, +36°]` (`102°` continuous wall of overlapping `30°` cones with zero safe gaps) at `36.85f -> 38.0f` and had no dodge movement before `39.8f`, causing all 8 party members to stand inside their own snapshotted cones when `25545` resolved at `39.30f`.
  - **Fix**: Implemented authentic CN Mogu (`莫古力`) stack-bait and sidestep timing synchronized to `HeavyImpact` ring resolutions (`33.0f` `0..6y`, `34.9f` `6..12y`, `36.8f` `12..18y`, `38.7f` `18..24y`, `40.6f` `24..30y`): outer members align onto `(GapBearing, 18.6y)` at `33.25f`, healers step inside `(GapBearing, 10.5y)` at `35.0f` (after `6..12y`), outer members run radially along `GapBearing` into `(GapBearing, 10.5y)` at `36.85f` (after `12..18y`, stacking all 4 cones of each half onto `GapBearing ± 15°` at `MercyConesAt = 38.10f` while leaving `300°` of the arena open), and all 8 members immediately sidestep `26°` to `(GapBearing ± 26°, 9.5y)` at `38.15f` (`0` hits across all 16 opening + Strength of the Ward cones, well inside `18y` before `18..24y` resolves at `38.7f`), plus added a `35.0f..39.4f` `MechanicTeaching` floor-guidance window.
  - Replaced `OuterPartySeparatesMercyBearingsBeforeTheThirdRingResolves` with `EachHalfStacksMercyBaitAndDodgesBeforeConesResolve` (seeds `2026, 7, 31`, verifying `<= 1°` 4-man stack-bait alignment at `38.1f`, `> 20°` cone clearance before `39.3f`, and `0` total targets hit across all `16` `25545` `ActionEffects`) and `StayingInBaitedMercyConeDies` negative verification.
- **In-Game Hot-Reload Boot-Folder Binary Sync (`Tools/PracticeConsole/EnvironmentInstaller.cs`, `Tools/verify-practice-update-check.ps1`)**:
  - `EnvironmentInstaller.InstallPlugin` now best-effort copies verified payload binaries (excluding `Moniqi.Practice.json` so older manifests preserve their original `WorkingPluginId` and version metadata) into unlocked older `installedPlugins\Moniqi.Practice\<oldVersion>` directories, allowing `/xlplugins` Disable -> Enable hot-reloads to pick up newly installed builds without restarting a running `ffxiv_dx11.exe` process that booted from an earlier version folder.

Console revision `639328414794957690` supersedes `639328328721784140` (legacy carrier revision `639328414794957689`), plugin version `0.8.11.0`, plugin build ID `aacd5bcb-9a35-4a5f-9653-ad087bb500b7`, frozen archive `F:\MoniqiBuilds\DsrMercyConcealedFix20261214-v0811`. Deployed and verified byte-for-byte in `E:\moniqi\Builds` and `%USERPROFILE%\AppData\Local\Moniqi\Console\PracticeClient\installedPlugins\Moniqi.Practice\0.8.11.0` (with unlocked hot-reload sync across active version directories).

### Frozen serial verification (`1,029` passed, `0` failed, `0` skipped)

All suites executed sequentially (`NUnit.NumberOfTestWorkers=0`, at most one `testhost` at a time, read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`) against the frozen `v0.8.11.0` binaries (`F:\MoniqiBuilds\DsrMercyConcealedFix20261214-v0811`), followed by a post-test manifest and binary audit confirming zero source or binary drift (`source-manifest.json` `3,104` entries; documentation edits follow that check):

- `update-check` (`39 passed, 0 failed, 0 skipped`) `Tools/verify-practice-update-check.ps1` · `D612D36AF4C3A7B6D4A12F0B911B1A9D8A5377876CFF95A0AD0CD1C0D9B3974F`
- `act-overlays` (`32 passed, 0 failed, 0 skipped`) `node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` · `374DCC1CBF03ADA0EBB1F55D2E49EE38D902D3503C0764D4A437616DABF96DC3`
- `client` (`68 passed, 0 failed, 0 skipped`) `ControlClientTests.exe` (unfiltered) · `72EB190E7168262F988E4EC8E2FF20CDFA072B5E933D2EDCC698D6FC5427D0D7`
- `bridge` (`121 passed, 0 failed, 0 skipped`) `Unfiltered` (`ControlBridgeTests.dll`) · `D0B10C597A41CA8443DA908D422918070B7DDC6F2657067C4B77356CBE184DB8`
- `relay` (`67 passed, 0 failed, 0 skipped`) `Unfiltered` (`AnoMech.Relay.Tests.dll`) · `B538706E0E937BACED2AA870326D9CFDB01FA11CB9C09AFCBE7D147A5770E1D9`
- `features` (`170 passed, 0 failed, 0 skipped`) `FullyQualifiedName~DragonsongP2StrengthOfTheWardScenarioTests|FullyQualifiedName~OpeningCountdownWithLiveGaugeReadbackCastsAcrossPartyAndDisposesCleanly|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~SummonerPetSmallScaleTests|FullyQualifiedName~DragonsongP3DrakeLifecycleTests|FullyQualifiedName~DragonsongConsoleFlowTests|FullyQualifiedName~EarnedPhaseRestoresAsPracticeWithItsSavedSeedAcrossConsoleInstances|FullyQualifiedName~DragonsongPresentationTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~NpcLimitBreakAllyTests|FullyQualifiedName~NpcLimitBreakLifecycleTests|FullyQualifiedName~DragonsongP6AbsorptionPresentationTests|FullyQualifiedName~DragonsongSpeechTests|FullyQualifiedName~DragonsongPhaseEndingTests` · `51D96C7C5ACB1E8273377FFBA762AD08DD53A55DBD73DF0E706E49F5D7294440`
- `encounter-core` (`532 passed, 0 failed, 0 skipped`) `Tools/encounter-validation/test-encounter-core.ps1` (`filter.txt` `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`, `regression.json` `FA987458EDB0D7BE9561E01F3FC0926C240CF458CAF0CAD0BEAB8605DF7F3988`) · `A30F4A538F78B96A0B928C6D718E6B8F8A497A0DE31BBAFA3D810D66D53A2D2A`

### Frozen SHA-256 inventory (`F:\MoniqiBuilds\DsrMercyConcealedFix20261214-v0811`)

| Frozen artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` (`3,104` entries) | `3D864BE221FEAF520E89090FAA39C43E4E5F4000598D966358792297E6D42B08` |
| `frozen-binaries.json` | `973C722BD2771D0428257275F6A4C8FC525FA9C489885DA90A9065861EA0302C` |
| `Moniqi.Practice.dll` (`0.8.11.0`) | `E3F6494B16653E4F74A8C5293808908BC963690D867B21A6E7323DA88D64404B` |
| `AnoMech.Relay.dll` | `97B3B3E4FF7CD164AAC1A4C9EB1852E56A41214C4E7841A29042DE833D96E549` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `891472B5EEE425A81296306ABF6BC0B6FCEEB34051420696D1F45FE5D57C4777` |
| `dist/Moniqi.Practice-legacy-console.zip` | `3FA1F50D2B5A09FE1AF5B610DD4E4E9E63089F1CB56CC8D694505467707C7AF9` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `3E1A590378B9957916B50296A078C5DBE3D925CDA237286FDDB2DE3798F9847E` |
| `dist/Moniqi-Practice-Windows.zip` | `EC3F499C48203D2486A68CA142C1D3873B95091FA385A55D5EF1A05102DA8885` |
| `dist/practice-updates/2026.11.25.0000.0000.json` | `8DD75D170FDEC36A89ED4335637305A61DA036D7DEC6F7DDC577F84A87FD8658` |
| `test-hosts/anomech-tests/AnoMech.Tests.dll` | `5AB110D1937F2A570215EC9467B43E7B0D133B4F8D7D0B62BAB2DF480EFCFC36` |
| `test-hosts/bridge-tests/ControlBridgeTests.dll` | `46686FC688CF2B19086E5725F018B58AFE152C2560EB495E792694ACFEA12AAC` |
| `test-hosts/client-tests/ControlClientTests.exe` | `8B10ACF6A810008AC8A54CDF40221616677046B53A6A56EE857A1BDA00CF0F74` |
| `test-hosts/relay-tests/AnoMech.Relay.Tests.dll` | `A27E2C72A862D80BFFE8C6B6D928487BDF9FD548BD2BA720EA17C171DFBE3EA6` |

---

## 1X. Futures Rewritten (`FRU`) P1 Live Gauge Re-Entrancy & Opening Countdown Fix, ACT DPS Overlay Preset Compatibility & Live Idle Preview, and `v0.8.10.0` Release (`2026-12-14` JST, SUPERSEDED BY `v0.8.11.0`)

**BUILT / FULL CORE, PROTOCOL, RELAY & PRESENTATION REGRESSION VERIFIED / DEPLOYED TO BUILDS & PRACTICECLIENT (`v0.8.10.0`)**

### Scope, modifications and distribution

Resolves the live-client Eden P1 (`FruEncounterScenario`) duplicate Jint job-session crash & lagging normal-toast countdown queue, and fixes ACT DPS overlay preset switching, skin schema compatibility (`MopiMopi2`, `Ikegami`, `horizoverlay`, `本地精简悬浮窗`, etc.), and live out-of-combat style preview in `塔塔露帮手` (`MoniqiConsole.exe`):

- **Eden (`FruEncounterScenario`) Re-Entrant Player Model Initialization & Opening Countdown Overlay (`Native/Runtime/AnoMech/Scenarios/Fru/Encounter/FruPartyCombat.cs`, `Control/ClientCombatJobModels.cs`, `Core/Game/PullCountdown.cs`, `tests/AnoMech.Tests/Scenarios/Fru/FruPartyCombatTests.cs`)**:
  - **Root cause fixed (`Invalid or duplicate job session`)**: In the live client (`UserActions.PresentJobGauge` -> `SyncPersonalHaste` -> `DirectResponseResolver.OwnsJobState` -> `FruPartyCombat.OwnsPlayerJobState` -> `FruPartyCombat.Model(player)`), `FruPartyCombat.Model` called `model.SetFriendlyParty(...)` before registering `models.Add(npc, model)`. That synchronous `PresentJobGauge` callback re-entered `Model(player)` while `player` was not yet in `models`, attempting to create duplicate Jint session `"fru-<instanceId>"` and throwing `JavaScriptException: Invalid or duplicate job session`. Every subsequent decision tick threw out of `FruPartyCombat.Tick()` at `TickAlternateRotation` before executing party skill dispatch (`due` / `TryInput` / `AdvanceModel`), halting casts across all 8 party members and leaving an orphaned `CombatJobModelBridge` life observer that threw `ObjectDisposedException` on `Leave()`.
  - **Fix**: `FruPartyCombat.Model` (and `ClientCombatJobModels.Model`) now registers `(npc, model)` in `models` (`liveJobModels`) immediately after construction and prior to `SetFriendlyParty`, with full rollback (`ActionConfirmed` detach, dictionary removal, and `model.Dispose()`) if post-registration setup throws, while keeping `disposed = true` ordered after summon cancellation and model disposal in `FruPartyCombat.Dispose()`.
  - **FRU Pull Countdown Display & Stall Guard (`PullCountdown.cs`)**: Extended `PullCountdown.Start` live countdown tracking (`OpeningCountdownDue = due`) to `FruEncounterScenario` and `RoomDragonsongRun` alongside `DragonsongRun`. Live FRU pulls now display the frame-accurate center-screen ImGui countdown (`PullCountdown.Draw()`, `15 -> 1 -> 0`) and clamp loading hitches to the pull boundary (`OpeningStep`) instead of enqueuing 7 sequential 3.5-second native `ToastGui.ShowNormal` popups that trailed 11+ seconds behind the actual `15.0s` pull.
- **ACT DPS Overlay Skin Compatibility & Live Out-of-Combat Style Preview (`Tools/PracticeConsole/ActOverlays.cs`, `ActMiniParse.cs`, `PracticeOverlayFiles.cs`, `ActMeter.html`, `ConsoleWindow.xaml`, `ConsoleWindow.xaml.cs`, `Tools/encounter-validation/test-act-overlays.cjs`)**:
  - **HAERU / Kagerou `isActive` String Contract & Complete ACT Tag Dictionary**: Adapted `ActMiniParse.Publish` to emit string `"true"` / `"false"` `isActive` for HAERU/Kagerou presets (`MopiMopi2`, `MopiMopi`, `Amethyst`, `kagerou`, where `lastDPS.isActive == "true"` rejected boolean `true`) while preserving boolean `isActive` for `ActMeter.html` and React/modern meters (`horizoverlay`, `CMSkin`, `Cactbot Rdmty/Xephero`). Expanded `ActOverlays.BuildCombatData` with non-null `Encounter.hits` / `swings` (`>= 1` on active damage or preview so `Ikegami`'s `r.hits < 1` guard updates), `CurrentZoneName`, and full per-combatant ACT tags (`healed%`, `tohit`, `crithit%`, `overHeal`, `damageShield`, `DirectHitCount`, `CritDirectHitCount`, `Last10DPS`..`Last180DPS`, `MAXHIT`, `MAXHEAL`) eliminating `ERROR` cells in `本地精简悬浮窗` and `NaN` merges in `MopiMopi2`.
  - **Immediate Out-of-Combat Style Switching & 25-Second Live Preview (`预览测试`)**: Synchronized `ActStyle.Text` on dropdown `SelectionChanged` before `LostKeyboardFocus` commits, ungated `ActMeter` observation when disconnected/in-inn/ready, added automatic 25-second live preview (`TriggerPreview`) on preset change plus an explicit **`预览测试`** button next to `复制地址` (using `lastRun` / history data or an 8-seat formation preview), added 0-damage actor-roster seeding during pull countdowns, and added automatic `ws://127.0.0.1:10501/ws` fallback in `ActMeter.html` when opened outside CEF `OverlayPluginApi` (e.g. OBS/browser).

Console revision `639328328721784140` supersedes `639328245779516375` (legacy carrier revision `639328328721784139`), plugin version `0.8.10.0`, plugin build ID `93a2c31a-8235-4da8-b423-9426f15b04b7`, frozen archive `F:\MoniqiBuilds\EdenP1AndActOverlayFix20261214-v0810`. Deployed and verified byte-for-byte in `E:\moniqi\Builds` and `%USERPROFILE%\AppData\Local\Moniqi\Console\PracticeClient\installedPlugins\Moniqi.Practice\0.8.10.0`.

### Frozen serial verification (`1,019` passed, `0` failed, `0` skipped)

All suites executed sequentially (`NUnit.NumberOfTestWorkers=0`, at most one `testhost` at a time, read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`) against the frozen `v0.8.10.0` binaries (`F:\MoniqiBuilds\EdenP1AndActOverlayFix20261214-v0810`), followed by a post-test manifest and binary audit confirming zero source or binary drift (`source-manifest.json` `3,104` entries; documentation edits follow that check):

- `update-check` (`38 passed, 0 failed, 0 skipped`) `Tools/verify-practice-update-check.ps1` · `60F6B4CB418EB3BC1A109AB6BD3AC7B26198FE6849D54E2F77A79A5D85E0CD5C`
- `act-overlays` (`32 passed, 0 failed, 0 skipped`) `node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` · `02147218C0B9C5F5E7F43C219ED52E649E30E10D75CDE3EF0730B9ACFB982AA0`
- `client` (`68 passed, 0 failed, 0 skipped`) `ControlClientTests.exe` (unfiltered) · `4BC7B4239B9EFB0F367161AA5A1366606361E9508900D072D43DC99822B6D162`
- `bridge` (`121 passed, 0 failed, 0 skipped`) `Unfiltered` (`ControlBridgeTests.dll`) · `A04C9CF5CACFD3A7AD41183039DC3F1A3FD533B97B0E727DBE19BFE3450FEDB5`
- `relay` (`67 passed, 0 failed, 0 skipped`) `Unfiltered` (`AnoMech.Relay.Tests.dll`) · `BB81F2159E1794292F5A6FAE02C159C543887F52DEF9424EDF2CD84B2563414F`
- `features` (`161 passed, 0 failed, 0 skipped`) `FullyQualifiedName~OpeningCountdownWithLiveGaugeReadbackCastsAcrossPartyAndDisposesCleanly|FullyQualifiedName~OpeningCountdownClockTests|FullyQualifiedName~SummonerPetSmallScaleTests|FullyQualifiedName~DragonsongP3DrakeLifecycleTests|FullyQualifiedName~DragonsongConsoleFlowTests|FullyQualifiedName~EarnedPhaseRestoresAsPracticeWithItsSavedSeedAcrossConsoleInstances|FullyQualifiedName~DragonsongPresentationTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~NpcLimitBreakAllyTests|FullyQualifiedName~NpcLimitBreakLifecycleTests|FullyQualifiedName~DragonsongP6AbsorptionPresentationTests|FullyQualifiedName~DragonsongSpeechTests|FullyQualifiedName~DragonsongPhaseEndingTests` · `BE24FD0A35CFFC7DEBA7D8CB5034C398F8C1F0E5EC067A9CA879CC6575FF8D4F`
- `encounter-core` (`532 passed, 0 failed, 0 skipped`) `Tools/encounter-validation/test-encounter-core.ps1` (`filter.txt` `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`, `regression.json` `E1A2C12B9B1F46E5BA30577DD824A7B047C21160107E2B08AEC88CFED322E1F2`) · `2D99627EB4F63E11999BEDCCB779D727CC8D1C7C7CF23081F47450C5FCAE1034`

### Frozen SHA-256 inventory (`F:\MoniqiBuilds\EdenP1AndActOverlayFix20261214-v0810`)

| Frozen artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` (`3,104` entries) | `022C7489F97296E802FDB5FCD94AE1091CA5BEA1D81F7B7AAB979B23BD73EF30` |
| `frozen-binaries.json` | `CB33D117C2805E3287240152C39DDA1F402BCF49D4F0C89D01A069B74CC88A78` |
| `Moniqi.Practice.dll` (`0.8.10.0`) | `29282F775575A8DD58347058948FB2DB8513B1001A8127247B2D387415E89224` |
| `AnoMech.Relay.dll` | `54A28978884D434F9D7D75F10CED266E3A4DC927146AF0737AA93A0121CDEEBD` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `67356992EF54A6E22AAC2CFD524D09D2545040353DB98634CDEE3D4E108431A7` |
| `dist/Moniqi.Practice-legacy-console.zip` | `CF91B4E625CA749F33F69C4E4CDACB566DBE770D16BF1ED35B0328D92D800A50` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `DDBA32D0D23D26D5DE7152EBCFEC506336E2A279370A73E7F2D2B40A326B0BB1` |
| `dist/Moniqi-Practice-Windows.zip` | `BDA0F4515DEBF88309B7612939B58A4F9AAE6A280FBDA5A3F9F2E02C7C60F747` |
| `dist/practice-updates/2026.11.25.0000.0000.json` | `85A91751A17605E9230B5CB3CBD1EF99F36FF48A0C8C7A1829F97CD3509B3A08` |
| `test-hosts/anomech-tests/AnoMech.Tests.dll` | `8FB72C738695912CDA6386A87EBCCD736F14E45287A546646213181D02E81DB6` |
| `test-hosts/bridge-tests/ControlBridgeTests.dll` | `46686FC688CF2B19086E5725F018B58AFE152C2560EB495E792694ACFEA12AAC` |
| `test-hosts/client-tests/ControlClientTests.exe` | `8B10ACF6A810008AC8A54CDF40221616677046B53A6A56EE857A1BDA00CF0F74` |
| `test-hosts/relay-tests/AnoMech.Relay.Tests.dll` | `A27E2C72A862D80BFFE8C6B6D928487BDF9FD548BD2BA720EA17C171DFBE3EA6` |

---

## 1Y. In-Run Seed Switching (`换点名`), DSR P3 Nidhogg Clone `WarpStart` Departure, Summoner Small `/petsize` Scaling & `v0.8.9.0` Release (`2026-12-14` JST, SUPERSEDED BY `v0.8.10.0`)

**BUILT / FULL CORE, PROTOCOL, RELAY & PRESENTATION REGRESSION VERIFIED / DEPLOYED TO BUILDS & PRACTICECLIENT (`v0.8.9.0`)**

### Scope, modifications and distribution

Delivers instant in-run mechanic seed switching & current-stage re-roll (`换点名`) in `塔塔露帮手` (`MoniqiConsole.exe`), fixes the DSR P3 Nidhogg clone (`0x313E`, skeleton `m0711`) standing departure animation, and scales all 6 oversized Summoner demi-summons and primals down to retail FFXIV Small `/petsize` proportions (`Pet.SmallScalePercentage / 100f`):

- **In-Run Seed Controls & One-Click Current-Stage Re-Roll (`Tools/PracticeConsole/ConsoleWindow.xaml`, `ConsoleWindow.xaml.cs`)**:
  - Replaced the collapsed optional seed expander with an always-visible in-run seed strip displaying live pull seed state (`LiveSeedText`: `本轮种子 <lastSeed> · 随机 / 已固定`), `固定种子` toggle (`FixedSeedCheck`), always-editable `SeedInput` (pressing `Enter` while in-arena locks and immediately restarts the active stage with that seed), `换一个` (`RollSeedBtn`), and `锁定本轮` (`LockLastSeedBtn`).
  - Added `换点名` (`RerollRestart`) to the stage control bar (`切阶段 / 重开 / 换点名 / 返回准备`): rolls a guaranteed-fresh positive seed (`!= lastSeed` and `!= SeedInput`) and immediately restarts the active stage. When invoked mid-pull during a continuous run (`DragonsongRun` or `FruEncounterScenario`) after progressing into a later stage (e.g. DSR `P1.5..P7` or FRU `P2..P5`), `ResolveLiveInRunStageId` jumps directly to that currently active stage with the new seed instead of resetting back to P1. When `继续上次进度` (`*.ResumePractice`) is selected with `固定种子` checked, `ResolveResumeConcretePhaseId` resolves the concrete stage ID so explicit user seeds override the archived checkpoint seed without altering `ControlDuty.Start(ResumeId)` baseline semantics.
- **DSR P3 Nidhogg Clone (`0x313E`, `m0711`) Standing Departure Animation (`Native/Runtime/AnoMech/Scenarios/Dragonsong/P3DiveFromGrace/DragonsongP3DiveFromGraceScenario.cs`, `P4Eyes/DragonsongP4EyesScenario.cs`, `tests/AnoMech.Tests/Scenarios/Dragonsong/DragonsongP3DrakeLifecycleTests.cs`)**:
  - Replaced `DrakeLeaps = 4573` (`chara/action/mon_sp/m0711/hide/mon_sp001.tmb`, which is actually Action `26820` `MirageDiveAOE` / `幻象冲` — blinking invisible at frame 0, appearing overhead at frame 5, slamming the floor at frame 14, and rebounding) with `ActionTimelineId.WarpStart` (`7737` / `0x1E39`, `chara/monster/m0711/animation/a0001/bt_common/warp/warp_start.pap` -> `cbbm_warp_1`, playing `SE_Vfx_Monster_m0711_wrp01.scd` at frame 10, `m0711_warp_1_c0x.avfx` at frames 14..25, smooth `C094` opacity fade `1.0 -> 0.0` at frames 17..25, and permanent `C124(0)` engine draw hide at frame 24).
  - Scheduled the final 4-tower clone departure at `SoulTetherAt + 2.35s` (allowing `Soul Tether` `26396` `mon_sp002` and `Last Geirskogul` `26378` `mon_sp003` 70-frame / `2.33s` animations to finish before warping out) and extended offstage parking delay after real-time `C124(0)` hide timelines from `0.92s` to `3.0s` sim-time (`>= 1.0s` real-time even at `3.0x` practice speed) in P3 and P4 so fast-forward practice never yanks active dive/warp VFX underground mid-animation.
- **Summoner Small `/petsize` Model Scaling (`Native/Runtime/AnoMech/Core/SimObjects/SimEnemy.cs`, `Multiplayer/PacketRecorder.cs`, `Multiplayer/PeerNatives.cs`, `tests/AnoMech.Tests/Core/SimObjects/SummonerPetSmallScaleTests.cs`)**:
  - Applied retail CN `Pet.SmallScalePercentage / 100f` via `IActorModelScale.TrySetModelScale` on spawn, `DrawObject` creation, and `IsModelReady` readiness for all 6 giant Summoner summons across Local Solo (player & AI bots) and Multiplayer (Host `RecordingBattleChara` & Peer `PeerProxy` mirrors), while keeping `Carbuncle` (`Pet[23]`, `100%`), `Seraph`, `Automaton Queen`, and hostile bosses untouched:
    - `Demi-Bahamut` (`Pet[10]`, `BNpcBase 6982`, `ModelChara 1930`): `0.10f` (`10%`, down from `0.30f`)
    - `Solar Bahamut` (`Pet[46]`, `BNpcBase 16926`, `ModelChara 4038`): `0.13f` (`13%`, down from `0.30f` / `40%`)
    - `Ruby Ifrit II` (`Pet[30]`, `BNpcBase 13505`, `ModelChara 3122`): `0.25f` (`25%`, down from `1.00f`)
    - `Demi-Phoenix` (`Pet[14]`, `BNpcBase 10488`, `ModelChara 2620`), `Topaz Titan II` (`Pet[31]`, `BNpcBase 13507`, `ModelChara 3124`), and `Emerald Garuda II` (`Pet[32]`, `BNpcBase 13506`, `ModelChara 3123`): `0.33f` (`33%`, down from `1.00f`).

Console revision `639328245779516375` supersedes `639327927951080985` (legacy carrier revision `639328245779516374`), plugin version `0.8.9.0`, plugin build ID `26aa434f-6c97-4deb-92a2-97c93eb099ca`, frozen archive `F:\MoniqiBuilds\SeedDrakeSummonScale20261214-v0890`. Deployed and verified byte-for-byte in `E:\moniqi\Builds` and `%USERPROFILE%\AppData\Local\Moniqi\Console\PracticeClient\installedPlugins\Moniqi.Practice\0.8.9.0`.

### Frozen serial verification (`1,009` passed, `0` failed, `0` skipped)

All suites executed sequentially (`NUnit.NumberOfTestWorkers=0`, at most one `testhost` at a time, read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`) against the frozen `v0.8.9.0` binaries (`F:\MoniqiBuilds\SeedDrakeSummonScale20261214-v0890`), followed by a post-test manifest and binary audit confirming zero source or binary drift (`source-manifest.json` `3,104` entries; documentation edits follow that check):

- `update-check` (`38 passed, 0 failed, 0 skipped`) `Tools/verify-practice-update-check.ps1` · `60F6B4CB418EB3BC1A109AB6BD3AC7B26198FE6849D54E2F77A79A5D85E0CD5C`
- `act-overlays` (`31 passed, 0 failed, 0 skipped`) `node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` · `C7920D497502E9D96C8E02AE6F4563EAF3F9B5B1644C46470F7CAB367ED5036F`
- `client` (`68 passed, 0 failed, 0 skipped`) `ControlClientTests.exe` (unfiltered) · `4BC7B4239B9EFB0F367161AA5A1366606361E9508900D072D43DC99822B6D162`
- `bridge` (`121 passed, 0 failed, 0 skipped`) `Unfiltered` (`ControlBridgeTests.dll`) · `FCBBDE3884891D45D70CB4EDE8D948FF961741DFC24AB19D6662DBD207A59FBC`
- `relay` (`67 passed, 0 failed, 0 skipped`) `Unfiltered` (`AnoMech.Relay.Tests.dll`) · `9F80A4DB2D0E5F07A036ED44C87B6F102729309F28C5632C3091C8040A77F55C`
- `features` (`152 passed, 0 failed, 0 skipped`) `FullyQualifiedName~SummonerPetSmallScaleTests|FullyQualifiedName~DragonsongP3DrakeLifecycleTests|FullyQualifiedName~DragonsongConsoleFlowTests|FullyQualifiedName~EarnedPhaseRestoresAsPracticeWithItsSavedSeedAcrossConsoleInstances|FullyQualifiedName~DragonsongPresentationTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~NpcLimitBreakAllyTests|FullyQualifiedName~NpcLimitBreakLifecycleTests|FullyQualifiedName~DragonsongP6AbsorptionPresentationTests|FullyQualifiedName~DragonsongSpeechTests|FullyQualifiedName~DragonsongPhaseEndingTests` · `DF886C99E12004B464D4C14448DDBB16CB0F384305AB900A93BC9160EB411146`
- `encounter-core` (`532 passed, 0 failed, 0 skipped`) `Tools/encounter-validation/test-encounter-core.ps1` (`filter.txt` `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`, `regression.json` `60141DC78924A4653A5CAC9463A6F91782AE55EF790F107D4A58AE9EA7130E73`) · `68E7609996B4C16596AA15627A4CA3E5EA822137D110D87777809A3C3B0EB243`

### Frozen SHA-256 inventory (`F:\MoniqiBuilds\SeedDrakeSummonScale20261214-v0890`)

| Frozen artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` (`3,104` entries) | `5DEEEE9072D2E7044581F35A231CAD34D2E5ECCBA2D458FD922C371B3B0E694F` |
| `frozen-binaries.json` | `4329AA6DE6017BBF0319155980AB6ABDBC22F6A91949E73C37546C23F9080722` |
| `Moniqi.Practice.dll` (`0.8.9.0`) | `B1F15CE606A106BFBF013D5C616A48580B2DCEDB850C60C49C9D4F5DFDF57161` |
| `AnoMech.Relay.dll` | `13E951B6C4EA2C3BF7CD538E8ED17808300AEBB22679F7E1E0995E7D63E966CD` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `77B0932FD951A83F17CDFEF11DB59E518F2ABC313ED514DB77D66AC9FCEDCCCE` |
| `dist/Moniqi.Practice-legacy-console.zip` | `992CD554094BFD5E0205B8DE2A7544EA3F8B973712ED95DE8D6F15AB7664C5F7` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `1D7EEF8AF58AAE4DD7E5D3D2313980F56FF99C3C632E2F234B6CE246D730C058` |
| `dist/Moniqi-Practice-Windows.zip` | `041E8589D34B50126FC5A15D6CCB5D0E15C19248CC1EA747183C5EBB31DAEF65` |
| `dist/practice-updates/2026.11.25.0000.0000.json` | `192329EEE0F57345FD781EF8E8B4B98C2A53E42B59359B8871EC5F1191FA8FBE` |
| `test-hosts/anomech-tests/AnoMech.Tests.dll` | `1C288DB99A3325D22D348BD40A2FABA885928BBA06537B1C963A01DFE2CC7D9B` |
| `test-hosts/bridge-tests/ControlBridgeTests.dll` | `46686FC688CF2B19086E5725F018B58AFE152C2560EB495E792694ACFEA12AAC` |
| `test-hosts/client-tests/ControlClientTests.exe` | `8B10ACF6A810008AC8A54CDF40221616677046B53A6A56EE857A1BDA00CF0F74` |
| `test-hosts/relay-tests/AnoMech.Relay.Tests.dll` | `A27E2C72A862D80BFFE8C6B6D928487BDF9FD548BD2BA720EA17C171DFBE3EA6` |

---

## 1Z. FRU & DSR Multiplayer Co-op + AI Bot Fill, Manual Limit Break, Persistent History, FRU/DSR Retail Presentation & `v0.8.8.0` Release (`2026-12-14` JST, SUPERSEDED BY `v0.8.9.0`)

**BUILT / FULL CORE, PROTOCOL, RELAY & PRESENTATION REGRESSION VERIFIED / DEPLOYED TO BUILDS & PRACTICECLIENT (`v0.8.8.0`)**

### Scope, modifications and distribution

Delivers full multiplayer room co-op with automatic empty-seat AI bot filling across Futures Rewritten (`fru`, Lv.100 / i735) and Dragonsong's Reprise (`dragonsong`, Lv.90 / i605), negotiated manual Limit Break gauge & execution controls, persistent multi-session pull history & KPI statistics in `塔塔露帮手` (`MoniqiConsole.exe`), retail-verified FRU & DSR phase transition / fog / BGM / clone presentation fixes, and `[DEPRECATED]` user-facing hiding of Ultima Weapon (`uwu`):

- **FRU (`Lv.100 i735`) & DSR (`Lv.90 i605`) Multiplayer Co-op with Empty-Seat AI Bots (`Multiplayer/*`, `Scenarios/Fru/Encounter/*`, `Scenarios/Dragonsong/DragonsongFight.cs`, `Core/Game/Game.cs`, `Windows/EdenScenePlayer.cs`, `Tools/PracticeConsole/ConsoleWindow.xaml.cs`)**:
  - Added `IRoomCombatScenario` and expanded `ProjectRoomDuty.All` / `ListedDuties` with full-duty & stage rooms for DSR (`dragonsong.combat90`, `P2..P7`) and FRU (`fru.full`, `P2`, `P2.5`, `P3`, `P4`, `P5`).
  - Made `LobbyPartyProvider` scenario-aware with 8-seat job deduplication (`Lv.100 i735` HP & 21-job bots/puppets for FRU; `Lv.90 i605` deduplicated bots for DSR) so unclaimed seats automatically spawn mechanic- + 21-job-combat-driven `SimPartyNpc` AI bots.
  - Enabled `FruPartyCombat` (`edenParty`) in `SessionMode.Host`, added `ActPeer` / `SetPeerAutoTarget` + remote `SimNetworkPuppet` MP sync & natural HP recovery, whitelisted `0x80000016` (`LayoutUpdate`) and `0x8000001F` (`MapChange`) in `PacketRules.DirectorCategories`, harvested FRU actors/tethers/enemy actions/pets in `SimAssets`, forwarded `ConfigurePracticeMaxHealth` / `TrySetEdenPlayerMaxHealth` / `TrySetDragonsongPlayerMaxHealth` on `PeerProxy`, routed remote Peer `Provoke`, `Interject`/`Head Graze`, `Reprisal`/`Addle`/`Feint`, and Limit Breaks on the Host, guarded Peer-side `FruEncounterScenario` callbacks when Host owns simulation state, and synchronized Peer FRU phase BGM cues (`FollowRoomPhase`).
- **Manual Limit Break (`极限技`) Controls & All-Job LB1/LB2/LB3 Execution (`Native/Shared/ControlProtocol/ControlContract.cs`, `ControlClient.cs`, `ControlRuntime.cs`, `GameRuntimeControlAdapter.cs`, `LimitBreakGauge.cs`, `LimitBreakHandler.cs`, `Mitigation.cs`, `JobActions.cs`, `ActionTargets.cs`, `SimParty.cs`, `SimCharacter.cs`, `ConsoleWindow.xaml*`)**:
  - Added capability-negotiated `desktopLimitBreak.v1` (`LimitBreakControlOptions`: `bars`, `units`, `locked`, `reserveForPlayer`; `LimitBreakSnapshot`: `locked`, `reserveForPlayer`, `canAdjust`; `"command.setLimitBreak"` for Local Solo and Room Host) while stripping unnegotiated fields for strict legacy IPC clients.
  - Extended `LimitBreakGauge` with pre-pull manual override preservation, `Locked` (auto-refill on spend without bumping `CastRevision`), `BotUsageDisabled` (`禁AI`), and clean `Restore()` reset on run end / zone exit.
  - Added Tank LB1 (`197 -> 194`, 20% DR 10s) and Tank LB2 (`198 -> 195`, 40% DR 15s), included DSR P4.5 `Haurchefant` (`RescueRecipient`) in circle Limit Break targets, and added manual resolution for Melee, PhysRanged, Caster, and Healer LB1/LB2/LB3 (including 50y party `ReviveFromLimitBreak()` on Healer LB3), exposed via `清空 / 1格 / 2格 / 3格 / 锁定 / 禁AI` controls in `塔塔露帮手`.
- **Persistent Pull History & Aggregate Statistics (`Tools/PracticeConsole/ConsoleWindow.History.cs`, `ConsoleWindow.RunLogStatistics.cs`, `ConsoleWindow.xaml`, `ConsoleWindow.xaml.cs`)**:
  - Persists up to 256 `HistoricalRunRecord`s in `%LOCALAPPDATA%\Moniqi\Console\Data\run-history-v1.json` via atomic `.tmp` replacement and `runId` upsert, keeping `logs-history-v1.bin` local P-rank ratings compatible on startup.
  - Added the `战绩历史` view with 4 aggregate KPI cards (`累计场次`, `通关 / 胜率`, `最高个人 DPS`, `最快通关 / 累计有效练习时长`), duty & outcome filters, paged pull selector (6/page), `最新一局` / `清空历史` actions, and full 8-seat damage breakdown & event-log inspection for any historical pull.
- **Futures Rewritten (`FRU`) Fog Concealment, All Phase Transitions, P4→P5 BGM Timing & Retail Details (`FruConstants.cs`, `FruFatebreakerOpening.cs`, `FruMirrorMirror.cs`, `FruIceSequence.cs`, `FruOracleSequence.cs`, `FruP3ApocalypseScenario.cs`, `FruJointSequence.cs`, `FruEncounterScenario.cs`)**:
  - Restored P1 `Utopian Sky` (`至天绝技`) fog concealment: uninterrupted `AnimationEnd = 4577` golden cloud shroud (`WarpStart` delayed to `+6.55s`), `Weather 4` (`UtopianFog` `薄雾`) from `+4.0s` to `+19.2s`, and `SpawnStatus(1621, 0x1)` (`Concealed` / `潜伏`) on all 8 `17820` clones, plus `218` tankbuster lockon on `Powder Mark Trail`.
  - Implemented `P1 -> P2` (`P2PlatformReveal`, `Weather 140`, `UsurperShow 4564`), `P2 Mirror, Mirror` real octant `MapEffect` slots `1..8` (`MirrorFirstSlot + octant`) + `4566/4580` timelines, `P2 -> P2.5 Iceveil` (`Weather 141 -> 142`, `FreezeFloor`, `IceCenterPiece`, `GaiaIceAura`, `Gaia -> Veil` tether `112`), `P2.5 -> P3` (`20136` BGM fade on IceVeil kill, `Junction 40226` blackout `Weather 132 -> 143` + `OracleStage/Floor` reveal + `BgmId.Oracle 20105`), P3 `259` `Black Halo` lockon + `Apocalypse` stage `MapEffect` (`Slot 40`) + `OracleHide 4576`, and `P4` `FragmentReveal` (`Slot 46`) + `oracle.RetainDefeatedBodyUntilDespawn = true`.
  - Calibrated `P4 -> P5` fusion cutscene & BGM drop: faded out P4 BGM `20137` at `t = 0s` of fusion stun `40232`, played `UsurperFusionHide (4578)` + `OracleFusionHide (4573)` with `VisionOfRyne` & `VisionOfGaia`, triggered `BattleTalk 56` + `OracleStage/Floor` hide + `Weather 132` at `+12.0s`, started `BgmId.Pandora (20099)` at **`+13.1s`** (`offset = 54.3s` on direct P5 entry) so its `+15.0s` orchestral drop aligns with Pandora's `+28.1..29.0s` emergence (`Weather 108` + `PandoraMonitorReveal`) and its fixed `294.9s` finale aligns with `Paradise Lost` enrage (`+308.0s`).
- **Dragonsong's Reprise (`DSR`) P3 Clone Landing, P6→P7 Transformation & Retail Details (`DragonsongConstants.cs`, `DragonsongZone.cs`, `DragonsongRun.cs`, `SimCharacter.cs`, `SimEnemy.cs`, `DragonsongP1PureOfHeartScenario.cs`, `DragonsongP2SanctityOfTheWardScenario.cs`, `DragonsongP3DiveFromGraceScenario.cs`, `DragonsongP3DiveFromGraceMoguAi.cs`, `DragonsongP4EyesScenario.cs`, `DragonsongP5DeathOfTheHeavensScenario.cs`, `DragonsongP6TouchdownScenario.cs`, `DragonsongP7Scenario.cs`)**:
  - Fixed P3 `Dive from Grace` (`堕天龙炎冲`) early Nidhogg clone (`0x313E`) landing and post-jump idle pop-back: parked `drakes` offstage at `Y = -1000` (`+0.92s` after `DarkJumps` and `DrakeLeaps`), cast `2.5s` / `5.0s` red tower omens from invisible floor `helpers` (`Y = 0`) while keeping `MoguAi` `Caster`/`Actor` tracking intact, and landed `drakes` with `4562..4565` (`m0711/show/mon_sp002..005.tmb`) + `SetVisibleInEnemyList(true)` at tower resolution; added `CustomDefeatTimeline` (`4575` in P3, `4578` in P6) and lines `32614` / `32602`. Also parked P4 `Mirage Dive` drakes offstage at `+0.92s` between waves and retained P4 allies on the bridge until the `deathAt + 6.03s` rewind flash.
  - Fixed P6 -> P7 transition & P7 landing: anchored full-duty `EyesArrive` to `progress.Defeated` (after both dragons fall), switched `AbsorptionCarrier` (`ModelChara 3140`) to `HiddenUntilShown` so `m0105` absorption VFX render, added `KingThordanP5` manual `_EnemyList` visibility, smoothed `Rise()` to `60 Hz`, applied dark-blue `邪天` weather (`170`) at `ShockwaveAt` (`199.44s`) before `Weather 47` (`217.0s`), attributed `ShockwaveP7`/`AlternativeEnd` to named helpers + `+1800` LB gauge credit, replaced P7 `DragonKingThordan`'s `4561` (767-frame invisible lead-in bug) at `P7 0.0s` with immediate `WarpEnd` + `PopIn(0)` reveal, and added `32620` (`Morn Afah's Edge`).
  - Initialized Territory `968` `DutyInitData` `MapEffects` (`9` slots at state `4`), activated outer skyward Dragon's Eye `MapEffect` (`0x00020001` / `0x00040004` on octant slots `0..7`) in P2 `Sanctity of the Ward` and P5 `Death of the Heavens`, added `Status 769` (`BurningChains`) + real-time `.BreaksWhen(StretchGt(32f))` to P5 `Holy Chain`, and added phase-transition BGM fades & `P2Narration` (`32623`).
- **`[DEPRECATED]` User-Facing Ultima Weapon (`uwu`) UI Entries (`Plugin.cs`, `ProjectRoomDuty.cs`, `GameRuntimeControlAdapter.cs`, `MainWindow.cs`, `ConsoleWindow.xaml.cs`)**:
  - `[DEPRECATED]` Hid user-facing `uwu` entries from `controlledDuties`, `ProjectRoomDuty.ListedDuties`, in-game `MainWindow`, and `MoniqiConsole.exe` duty pickers while preserving all internal `Uwu*` classes and `ProjectRoomDuty.FromWire` compatibility for headless Lv.70 `i375` regression coverage.

Console revision `639327927951080985` supersedes `639327821541253196` (legacy carrier revision `639327927951080984`), plugin version `0.8.8.0`, plugin build ID `e2971cf6-7a23-4d76-a7e7-c9892c6a6bc9`, frozen archive `F:\MoniqiBuilds\CoopLbHistoryPresentation20261214-v0880`. Deployed and verified byte-for-byte in `E:\moniqi\Builds` and `%USERPROFILE%\AppData\Local\Moniqi\Console\PracticeClient\installedPlugins\Moniqi.Practice\0.8.8.0`.

### Frozen serial verification (`983` passed, `0` failed, `0` skipped)

All suites executed sequentially (`NUnit.NumberOfTestWorkers=0`, at most one `testhost` at a time, read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`) against the frozen `v0.8.8.0` binaries (`F:\MoniqiBuilds\CoopLbHistoryPresentation20261214-v0880`), followed by a post-test manifest and binary audit confirming zero source or binary drift (`source-manifest.json` `3,097` entries; documentation edits follow that check):

- `update-check` (`38 passed, 0 failed, 0 skipped`) `Tools/verify-practice-update-check.ps1` · `F769F819938305CE46D1D6390F360DAD1BFDA97D9A046DFC55DFAD3778B04D6C`
- `act-overlays` (`31 passed, 0 failed, 0 skipped`) `node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` · `781304B993A7E6A1EE41EAE36F7C5ABC92F5CC889905399F507742D0AD647EF1`
- `client` (`68 passed, 0 failed, 0 skipped`) `ControlClientTests.exe` (unfiltered) · `4BC7B4239B9EFB0F367161AA5A1366606361E9508900D072D43DC99822B6D162`
- `bridge` (`121 passed, 0 failed, 0 skipped`) `Unfiltered` (`ControlBridgeTests.dll`, incl. `LimitBreakControlNegotiationAndCommandRoundTripOnlyOnNegotiatedConnection`) · `09E40AAB3CFD55DB7A99F51AA6D48B42CA951B81CA8FAD52F3862F05A6148C4E`
- `relay` (`67 passed, 0 failed, 0 skipped`) `Unfiltered` (`AnoMech.Relay.Tests.dll`) · `35D10EC91FEF06696A6D0EA08E706F94310F811C6EA18A6E4C2BE0ACB8F2E3CA`
- `features` (`126 passed, 0 failed, 0 skipped`) `FullyQualifiedName~RoomCombatTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~NpcLimitBreakAllyTests|FullyQualifiedName~NpcLimitBreakLifecycleTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~DragonsongPresentationTests|FullyQualifiedName~DragonsongP3DrakeLifecycleTests|FullyQualifiedName~DragonsongP6AbsorptionPresentationTests|FullyQualifiedName~DragonsongSpeechTests|FullyQualifiedName~DragonsongPhaseEndingTests` · `1AC21EA59A78A83C472C7335EA4AFA099E119FF3B20E0E57D637BD675D60D462`
- `encounter-core` (`532 passed, 0 failed, 0 skipped`) `Tools/encounter-validation/test-encounter-core.ps1` (`filter.txt` `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`, `regression.json` `35FE9948D82381915A94AF325E82D50BE7A30F5A0A7F14358A09D14EA1402317`) · `2C9A656989F240B892164E84A4EB9E5ECE11B1EAABB95DEB127371A0BABA710F`

### Frozen SHA-256 inventory (`F:\MoniqiBuilds\CoopLbHistoryPresentation20261214-v0880`)

| Frozen artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` (`3,097` entries) | `E28F0BB09A92CCB479227782F48622E29C1C6D45865754FFC873BD8F5FE099C0` |
| `frozen-binaries.json` | `F18AB006FEF1DB032D0597B2E563F0F3C50EA508931B3EDBE6A4EE4A7EE1038C` |
| `Moniqi.Practice.dll` (`0.8.8.0`) | `8353E407BC71F3398BF1C2AE71EBE5078215EB0C1DFA43E937CDFEF4D69183BC` |
| `AnoMech.Relay.dll` | `0359785C0AF411D471AC7EF2CC542F884FC8F3967B96ECF028161F468C6C925E` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `35EACDCD42E27A9490CC4D706302E0819D4184FE6EFBEDD8C3E07A774750E086` |
| `dist/Moniqi.Practice-legacy-console.zip` | `B6BC7C44D4C6BCFF902991243D24C895E16F08459E98DE17BA9C0624D1B7ED2D` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `5A0CC480C21DD4C97159F833F55BBF97676C247B6C0F306C242B00D4B24713BC` |
| `dist/Moniqi-Practice-Windows.zip` | `18177B7A699A92552F98D9A3EAB4F8494BBE6878B8B36C86E0634E9522C4DE85` |
| `dist/practice-updates/2026.11.25.0000.0000.json` | `C7FD7CE5EF05B5CEE9D1981998143B1CEBAF83B2D29E114053D9D1F1AFB372E5` |
| `test-hosts/anomech-tests/AnoMech.Tests.dll` | `E451A626E72429BB0159190D1ADE921203D7FBE997432F10D9B951BB4DFFCC1E` |
| `test-hosts/bridge-tests/ControlBridgeTests.dll` | `46686FC688CF2B19086E5725F018B58AFE152C2560EB495E792694ACFEA12AAC` |
| `test-hosts/client-tests/ControlClientTests.exe` | `8B10ACF6A810008AC8A54CDF40221616677046B53A6A56EE857A1BDA00CF0F74` |
| `test-hosts/relay-tests/AnoMech.Relay.Tests.dll` | `A27E2C72A862D80BFFE8C6B6D928487BDF9FD548BD2BA720EA17C171DFBE3EA6` |

---

## 1A. Zero-Setup Clean-Machine Bootstrap, Self-Update & `v0.8.7.0` Release (`2026-12-14` JST, SUPERSEDED BY `v0.8.8.0`)

**BUILT / FULL CORE & ZERO-SETUP REGRESSION VERIFIED / DEPLOYED TO BUILDS, PRACTICECLIENT & GIT (`main` + `updates`)**

### Scope, modifications and distribution

Remediates all clean-machine zero-setup deployment, network fallback, self-update, and local-world Dalamud injection blockers in `塔塔露帮手` (`MoniqiConsole.exe`) while bumping `Moniqi.Practice` to `0.8.7.0` on top of the verified `FiveJobsMechanicsFix20261213-r2` combat and encounter baseline:

- **Single-drive (`C:\`) cache fallback (`Tools/PracticeConsole/EnvironmentInstaller.cs`, `EnvironmentInstaller.Bootstrap.cs`)**:
  - Replaced the hard `IOException` on OS-volume roots with `ResolveCachePath`: honors explicit rooted `MONIQI_CACHE_ROOT`; otherwise prefers `F:\`, then the console's own volume if non-OS, then any ready fixed non-OS volume with `>= 512 MiB` free space, and cleanly falls back to `%LOCALAPPDATA%\Moniqi\Console\Cache` on single-drive `C:\` PCs.
- **Portable x64 `.NET 10` runtime detection & zero-UAC provisioning (`EnvironmentInstaller.Bootstrap.cs`, `EnvironmentInstaller.cs`, `PracticeUpdates.cs`)**:
  - Added 64-bit `ProgramW6432\dotnet` (`Microsoft.WindowsDesktop.App` + `Microsoft.NETCore.App` + `hostfxr.dll` `10.x`) and `PracticeClient\runtime` (`hashes-<RuntimeVersion>.json`) detection.
  - When missing (or when preparing `LocalPracticeWorld`), automatically downloads `dotnet-runtime-<ver>-win-x64.zip`, `windowsdesktop-runtime-<ver>-win-x64.zip`, and `hashes-<ver>.json` from `https://aonyx.ffxiv.wang/Dalamud/Release/Runtime/...`, verifies every file's MD5 digest against `hashes-<ver>.json` inside staging, and injects `DOTNET_ROOT`, `DOTNET_MULTILEVEL_LOOKUP=0`, and `DALAMUD_RUNTIME` into `LoginStartInfo` and `Dalamud.Injector.exe`.
- **First-time `launcherConfigV3.json` auto-seeding, game auto-detection & local-world Dalamud injection (`EnvironmentInstaller.Bootstrap.cs`, `LocalPracticeWorld.cs`, `ConsoleWindow.xaml.cs`)**:
  - Added `EnsureLauncherConfig` to pre-seed/repair `GamePath`, `InGameAddonEnabled = true`, `InGameAddonLoadMethod = "EntryPoint"`, `LauncherLanguage = "SimplifiedChinese"`, and `PatchPath` while preserving existing user launcher preferences, plus `DetectGameExecutable()` startup auto-detection across running processes, launcher configs, Windows Uninstall registry keys, and standard CN directories.
  - Updated `LocalPracticeWorld.Launch` (`免登录启动`) to provision verified Dalamud (`15.0.4.2`), `Moniqi.Practice`, portable `.NET 10` runtime, and SHA-1-verified `dalamudAssets` (`https://aonyx.ffxiv.wang/Dalamud/Asset/Meta` with CN university CTAN font mirrors), then launch `ffxiv_dx11.exe` through `Dalamud.Injector.exe launch --mode=entrypoint --no-sandbox`.
- **HTTPS GitHub mirror fallbacks, `updates` feed package fallback & in-place `MoniqiConsole.exe` self-update (`PracticeUpdates.cs`, `EnvironmentInstaller.Bootstrap.cs`, `Tools/build-practice-console.ps1`, `Tools/verify-practice-update-check.ps1`, `首次使用.txt`)**:
  - Added `CandidateDownloadUrls` (`fastly.jsdelivr.net` for `raw.githubusercontent.com`, `ghfast.top`, `gh-proxy.com`) and automatic fallback from GitHub Release URLs to `updates`-branch `packages/<sha256>/Moniqi.Practice.zip` and `packages/<sha256>/Moniqi-Practice-Windows.zip` while enforcing HTTPS and 64-hex SHA-256 verification on all downloaded packages.
  - Extended `build-practice-console.ps1` and `ReleaseInfo` with backwards-compatible `consoleHash`, `consoleZipHash`, and `consoleZipUrl`; `CheckAndUpdate` now extracts verified `Moniqi-Practice-Windows.zip` updates in place via `.old.bak` atomic rename, cleans `.old.bak` files on startup, and relaunches the updated console.

- **Frameless `WindowChrome` Frontend & 4-Theme Semantic Palette Overhaul (`ConsoleWindow.xaml`, `ConsoleWindow.xaml.cs`, `ConsoleWindow.Formation.cs`, `ConsoleWindow.RunLogs.cs`)**:
  - Replaced default Win32 window chrome and unstyled Aero controls with a hardware-accelerated `WindowChrome` unified top bar, custom vector `CheckBox`, flat chevron `Expander`, slim floating `ScrollBar`, and flat rounded `ProgressBar` templates.
  - Replaced the previous muddy brown/navy palettes and hardcoded dark-sidebar colors with a 26-token semantic theme engine powering 4 cohesive high-contrast themes: `暗金` (Obsidian Slate & Champagne Gold), `星夜` (Astral Midnight & Crystal Blue), `墨玉` (Graphite & Celadon Jade), and `浅色` (Porcelain Ivory & Royal Bronze with matching light sidebar).
  - Refined primary/secondary/danger action hierarchy (`进入场地` / `▶ 开始练习` primary grid vs `切阶段`/`重开`/`返回准备` + `退出`), balanced 5-item toggle cards with active `AccentSoft` tint, active speed-preset pill highlighting, `PartnerChoice` dance-partner display, and clean 8-seat run-meter cards.

Console revision `639327821541253196` supersedes `639327778405075957` (legacy carrier revision `639327821541253195`), plugin version `0.8.7.0`, plugin build ID `26158c08-9055-4631-ad57-6dab58587a47`, frozen archive `F:\MoniqiBuilds\ConsoleUiRedesign20261214-v0870` (native plugin binary unchanged from `ZeroSetupRelease20261214-v0870`). Deployed and verified byte-for-byte in `E:\moniqi\Builds` and `%USERPROFILE%\AppData\Local\Moniqi\Console\PracticeClient`.

### Frozen serial verification (`789` passed, `0` failed, `0` skipped)

All suites executed sequentially (`NUnit.NumberOfTestWorkers=0`, at most one `testhost` at a time, read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`) against the frozen `v0.8.7.0` binaries (`ConsoleUiRedesign20261214-v0870` + identical `Moniqi.Practice.dll` `547E6D47...`), followed by a post-test manifest and binary audit confirming zero drift (`source-manifest.json` `2,844` entries; handoff edit follows that check):

- `update-check` (`38 passed, 0 failed, 0 skipped`) `Tools/verify-practice-update-check.ps1` · `ABAB86BB5E34354D88751160383B0E162A27F1B64E0F620E30B67B0C33B4089D`
- `act-overlays` (`31 passed, 0 failed, 0 skipped`) `node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` · `DFC30B49FBDF537888592D43CB2FD7B326E9CFAC1DFF8AC000D8189456F01F26`
- `client` (`68 passed, 0 failed, 0 skipped`) `ControlClientTests.exe` (unfiltered) · `52AF1C91FC4343B2B6F74CD0CCE1C6ABB3C2961773BE832E2A8FB4428EB79E73`
- `bridge` (`120 passed, 0 failed, 0 skipped`) `Unfiltered` (`ControlBridgeTests.dll`) · `7278EA94BF997FE1AD2D6EB2695EA868C08BA46BA1A5031929F74F217D3FC817`
- `encounter-core` (`532 passed, 0 failed, 0 skipped`) `Tools/encounter-validation/test-encounter-core.ps1` (`filter.txt` `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`, `regression.json` `4418966D31EB57743A81C217B7B5FC6701E808A123F0414C28E0DC37BFC49300`) · `95EE3AA73D1FD9034069EDB8286BE3A2FA42E4AF98AEFD2B6ABAA388AF443516`

### Frozen SHA-256 inventory (`F:\MoniqiBuilds\ConsoleUiRedesign20261214-v0870`)

| Frozen artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` (`2,844` entries) | `DCFD3A791E8E2828152D163DB02E2E18E909D7BE12E5142AFF9B61C0DE4F99A1` |
| `frozen-binaries.json` | `580EF85B28206BAA738F3B9395FC23540412AEA408B0F820F65643D807C54FA8` |
| `Moniqi.Practice.dll` (`0.8.7.0`) | `547E6D4718532B2D8EE664989A7B66E3D3367F9E18820272EEDC6B30B9E31960` |
| `AnoMech.Relay.dll` | `7454700DDEB3391538E3519C5A58339794D5F80A8349BF915813826F57BF1527` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `F54F30137B025AFC69F36872430E3D3896B7B9B9979B87A486500C4F8B0F37D7` |
| `dist/Moniqi.Practice-legacy-console.zip` | `1EE9B49432860D15BE8B54A2EC66A1BED624CC50CC7687DDA45760BB0E91D56F` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `786BDDD16A84BB0A5B53A93DE47A39702B79592CBAAFB278AF15A547E29A6BDA` |
| `dist/Moniqi-Practice-Windows.zip` | `76282018D0C6B0D4066B4B4AEB8843E98AA4E21EE2D01066BBE0D586945FB17D` |
| `dist/practice-updates/2026.11.25.0000.0000.json` | `90270359454FEA692FDE1AAAF2A6AC3CC60CD515FC62511459C96391F614B88B` |
| `test-hosts/anomech-tests/AnoMech.Tests.dll` | `6902BCDB46AC1870A4467D00EABA7EDD6A04FC6B2F95F9243FEF512A83426A81` |
| `test-hosts/bridge-tests/ControlBridgeTests.dll` | `27B07FEE4291E2E851C0A6E067EFB1FFD23A2A953DF874B433AE1E21D7A3FC73` |
| `test-hosts/client-tests/ControlClientTests.exe` | `8E51FCE87232BC4157F18039AE30D9312A26AD97D12628550411E9D05C71F198` |

---

## 1B. Five DPS Rotations, Native Bridge, Frame-Time Caching & Encounter Hazard Audit (`2026-12-13` → `2026-12-14` JST, INCLUDED IN `v0.8.7.0`)

**BUILT / FULL CORE & OFFLINE REGRESSION VERIFIED / DEPLOYED TO BUILDS & PRACTICECLIENT**

### Scope, modifications and distribution

Second-pass audit and remediation across Viper (`VPR`), Reaper (`RPR`), Black Mage (`BLM`), Pictomancer (`PCT`), and Samurai (`SAM`) at Lv.90 (`i605` Dragonsong) and Lv.100 (`i735` Eden/FRU), Jint script preparation frame-time optimization, and FRU / DSR / UWU encounter hazard guards while preserving 100% of the ACT overlay, MiniParse, local meter, and run-history console updates:

- **JobEngine bundle & headless reactions (`Tools/JobEngineBuild/build.cjs`, `source-fixes.cjs`, `headless/reactions.ts`, `Native/JobEngine/Generated/job-engine.js`, `manifest.json`)**:
  - `RPR`: Enforced `ENHANCED_GIBBET` on `UNVEILED_GIBBET` and `ENHANCED_GALLOWS` on `UNVEILED_GALLOWS` `validateAttempt`.
  - `BLM`: Granted Umbral Mana (`+10,000 MP` in UI3) when confirming `PARADOX` while in Umbral Ice (`getIceStacks() > 0`).
  - `SAM`: Cleared `KAESHI_OGI_READY` on any non-`OGI_NAMIKIRI` / non-`KAESHI_NAMIKIRI` weaponskill confirmation; added incoming-damage `TENGENTSU` / `THIRD_EYE` reaction (`+10 Kenki` and `3854 TENGENTSUS_FORESIGHT`).
- **Jint AST caching (`Native/JobEngine/EngineSession.cs`)**:
  - Cached `Engine.PrepareScript` once per process for the console bootstrap and the `1.4 MB` `Moniqi.JobEngine.Bundle.js` AST and raised the per-invocation Jint timeout from `5s` to `15s`, eliminating repeated 37,000-line JS parsing stalls during pull startups and multi-party test suites.
- **Native gauge, status projection, personal haste & bridge (`SourceJobGaugeMirror.cs`, `CombatJobNativeData.cs`, `CombatResolutionJobState.cs`, `CombatJobModelBridge.cs`, `CombatJobIncomingDamage.cs`, `UserActions.cs`, `Blm90Session.cs`, `ClientCombatPlayerModels.cs`)**:
  - `VPR`: Mirrored `COIL_OGCD_READY -> 7`, `DEN_OGCD_READY -> 8`, and `UNCOILED_OGCD_READY -> 9` into `ViperGauge.SerpentComboState` (`<< 2`, matching `Action.csv` `104:7/8/9`); added Viper combo continuations (`ActionMarker` `Param0 == 1`) and `3668/3669/3670` native follow-up statuses.
  - `RPR`: Mapped `("RPR", "PERFECTIO_PARATA", 3860)` for `CombatReaperActionPolicy.Level100`; projected untimed `2594 SOULSOW` and follow-up statuses `2595/2845/2600`.
  - `SAM`: Mirrored Lv.90 `TSUBAME_GAESHI_READY` + `KAESHI_TRACKER` into `SamuraiGauge.Kaeshi`; projected zero-stack `1299 Fuka` (`1233/1298/1299`) and wired `CombatJobIncomingDamage` for `TENGENTSU` / `THIRD_EYE`.
  - `BLM` & `PCT`: Fixed benchmark DSR Lv.90 local-player `CreatePlayerModel` (`selectedDsr90`) to select `CombatDsrLeyLinesRules.Profile90` without requiring an actual-equipment override (enabling `3870 THUNDERHEAD`, instant cast statuses, and `3573 LEY_LINES` natively); filtered unready/unadmitted entries before `Blm90Session.FindBest`; scoped Lv.90 `STARRY_MUSE` party broadcast strictly to `3685` while keeping `3688/3689/3690` `self`-scoped; confirmed non-hostile self-grants at `CompleteInput` across `VPR`, `RPR`, `BLM`, `PCT`, and `SAM` when bosses go untargetable mid-flight.
  - Dynamic personal haste (`UserActions.cs`): Generalized `LevelSync.TryChangeHaste` across `SAM` (`1299 -> 87`), `VPR` (`3669 -> 85`), and `BLM` (`738 -> 85`) at Lv.90 & Lv.100 with clean restoration to `100` on buff expiry, death, scenario restart, disable, and session end.
- **Shared action policy & encounter/movement guards (`CombatJobActionPolicy.cs`, `CombatNavigationActions.cs`, `ClientCombatPlayerAi.cs`, `ClientCombatJobModels.cs`, `ClientCombatLeyLines90.cs`, `ClientCombatBossModTraining.cs`, `ClientCombatP1Preparation.cs`, `DragonsongPartyCombat.cs`, `FruPartyCombat.cs`, `FruPlayerCombat.cs`, `FruPartyProfile.cs`, `FruP3UltimateRelativityAi.cs`, `UwuPlumeParty.cs`, `UltimateSuppressionAi.cs`)**:
  - `BLM` Lv.100: Switched `CountdownSpell(25, 100)` and cold opener to `154 Blizzard III` so the opener enters AF3 with `10,000 MP + 3 UH` and lands two `36989 Flare Star` casts; synced `SimPlayer` MP in `FruPartyCombat.AdvanceModel`; allowed `36988 Retrace` (`placementRange = 0`) in `SubmitEdenPlayerField`; added DSR Lv.90 untargetable downtime `Transpose` / `Umbral Soul`.
  - `PCT` Lv.90 & Lv.100: Protected `MONOCHROME_TONES` from `SUBTRACTIVE_PALETTE` overwrite; protected `PORTRAIT > 0` before Living Muses; blocked `0p` Motif hardcasts during active `Starry Muse` / raid-buff burst windows; enabled Lv.90 untargetable `PreparePictomancerCanvas`, `inspire`, and `34675 Starry Muse` ground placement.
  - `SAM`, `RPR`, `VPR`, `NIN`: Ranked `KAESHI_*` ahead of `HIGANBANA`, protected `SAM_TWO_READY` active combos from `MEIKYO_SHISUI`, and reserved Kenki for returning `HISSATSU_SENEI`; guarded Lv.90 `COMMUNIO` on `LEMURE_SHROUD == 1`, prevented `SOUL_REAVER`/`EXECUTIONER` overwrites and `SOUL > 50` overcaps, and added range fallbacks (`HARPE`, `HARVEST_MOON`, `WRITHING_SNAP`); ranked `FLEETING_RAIJU` ahead of dash `FORKED_RAIJU`.
  - Encounter & movement safety: Unified `IsTargetedGapCloser` / `BlocksTargetedGapCloser` across all targeted dashes in FRU and DSR P6/P7; prevented `SubmitPlayerPartyAbility` from acting or calling `AutoFaceTargetPosition` while `!IsAlive() || ActionsLocked || MovementLocked`; extended FRU P3 `Shadoweye` outward facing hold across `StunAt` (`51.75s`) with an exact pre-stun outward snap; restored AST-in-H2 burst-anchor borrowing in `FruPartyProfile`; added a `4s` manual-player timeout in DSR `ClientCombatP1Preparation`; expanded `UwuPlumeParty` to all 21 jobs and set `jitter: 0` on `UltimateSuppressionAi` `Eruptions1..3`.

Console revision `639327718349949424` supersedes `639327338057506464` (legacy carrier revision `639327718349949423`), plugin build ID `7501978d-c28c-4384-b13b-3756a9f689af`, archive `F:\MoniqiBuilds\FiveJobsMechanicsFix20261213-r2`. Both `E:\moniqi\Builds` and `%USERPROFILE%\AppData\Local\Moniqi\Console\PracticeClient` were updated and verified byte-for-byte against the frozen package (`Moniqi.Practice.dll` SHA-256 `8112900861055DAAC8088D6109838C24348889E2448E377842F3FF6E9DF1CBF5`). Running processes (`ffxiv_dx11.exe` / `MoniqiConsole.exe`) retain their in-memory images until restarted or reloaded.

### Frozen serial verification (`1,052` passed, `0` failed, `0` skipped)

All suites executed sequentially (`NUnit.NumberOfTestWorkers=0`, at most one `testhost` at a time, read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`) against the frozen `FiveJobsMechanicsFix20261213-r2` binaries, followed by a post-test manifest check confirming zero source or binary drift (`source-manifest.json` `3,580` entries; handoff edit follows that check):

- `act-overlays` (`31 passed, 0 failed, 0 skipped`) `node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` · `246BC05F414A1CE32BD91A36FCBAE72690F513379812968BF8A5870C5A73F052`
- `client` (`68 passed, 0 failed, 0 skipped`) `ControlClientTests.exe` (unfiltered) · `4BC7B4239B9EFB0F367161AA5A1366606361E9508900D072D43DC99822B6D162`
- `bridge` (`120 passed, 0 failed, 0 skipped`) `Unfiltered` (`ControlBridgeTests.dll`) · `279B4760200397EBD2277DFBCC97E08AF9E257EFBD41F8F7B8D54F937E87E6F2`
- `dragonsong` (`52 passed, 0 failed, 0 skipped`) `FullyQualifiedName~DragonsongJobMechanicFacingTests|FullyQualifiedName~DragonsongP6PlumeTankSeatTests|FullyQualifiedName~DragonsongP6PlumeSupportPlanTests|FullyQualifiedName~BenchmarkPlayerBlackMage90SelectsLeyLinesProfileWithoutActualEquipmentOverride` · `FBBBD72226B60ED32802D0D9E8BBF1B68AD4C74D4ECF9B14FE738BFDA3B06E98`
- `eden` (`69 passed, 0 failed, 0 skipped`) `FullyQualifiedName~FruJobMechanicsAuditTests|FullyQualifiedName~FruMeleeRecoveryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~FruP3OracleRouteTests|FullyQualifiedName~FruOracleShadoweyeRecoveryTests` · `5FA8176C8DB380093F76A79920F5415DC7806A8A2F684DA0175B758364627E01`
- `report` (`22 passed, 0 failed, 0 skipped`) `FullyQualifiedName~LastRunTests|FullyQualifiedName~LastRunLogTests|FullyQualifiedName~RunReportWireTests` · `761485F45176F0CCA276467B8E59533B595918FD197EC13C62EC2E2034690884`
- `audit5` (`6 passed, 0 failed, 0 skipped`) `FullyQualifiedName~ViperSelectsWrithingSnapOutsideMeleeAndEmitsComboContinuationOnSting|FullyQualifiedName~ReaperEnforcesUnveiledEnhancementHoldsLevel90CommunioAndRetainsPerfectioOnBossHide|FullyQualifiedName~BlackMage100IceParadoxRestoresManaAndColdOpenerLandsTwoFlareStars|FullyQualifiedName~PictomancerProtectsMonochromeSpendsPortraitBlocksBurstMotifAndScopesLevel90StarryMuse|FullyQualifiedName~SamuraiClearsKaeshiOgiOnOtherWeaponskillsPrioritizesKaeshiAndPopsTengentsu` · `9BCC3A4AF10253AECCCA81684B1BD46886F4281F5CB1DFEA13184EE9E215D742`
- `jobs` (`152 passed, 0 failed, 0 skipped`) `FullyQualifiedName~CombatAllJobsBridgeTests|FullyQualifiedName~DragonsongPlayerPolicy|FullyQualifiedName~Selected90GenericPolicy|FullyQualifiedName~Selected90ScholarUsesSlidecastBudget|FullyQualifiedName~CombatNpcRecoveryPolicyTests|FullyQualifiedName~CombatWeaponHitRecoveryPolicyTests|FullyQualifiedName~AllJobsSettleOneDiscreteHitAndDoNotRepeat|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~PeriodicDamageUsesOneDrawPerAppliedTick|FullyQualifiedName~AutoNumbersFlagsHpAndConfirmedCounterUseOneIndependentRoll|FullyQualifiedName~CombatJobModelBridgeTests.EdenReaperProjectsThePvePerfectioStatusOnlyInItsOwnProfile|FullyQualifiedName~CombatJobModelBridgeTests.EdenDelayedRangedFillerRechecksTheLiveMeleeCombo|FullyQualifiedName~CombatJobModelBridgeTests.EdenDancerRecoversAnUnaffordableDawnAndResolvesTransformedSaber|FullyQualifiedName~CombatJobModelBridgeTests.EdenSummonerOnlyHoldsDemiForAnAdmittedPrimalOrRite|FullyQualifiedName~CombatJobModelBridgeTests.ViperCoilOnlyOpensItsOwnLevelSyncedFollowUps` · `CD5778A0F76C1CFF3C756DB9B765C8E721AD7B09C6F481BE190D977623B4209D`
- `encounter-core` (`532 passed, 0 failed, 0 skipped`) `Tools/encounter-validation/test-encounter-core.ps1` (`filter.txt` `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8`, `regression.json` `4037BB6917F05ABD0693C0753CE4C04F71CC848EFE762230F435416A2E34711F`) · `F30AD3F3E2CA7721ADD26935B62B0A88F1D04B6961824089FF1FAE8CFD1CA1EF`

### Frozen SHA-256 inventory (`F:\MoniqiBuilds\FiveJobsMechanicsFix20261213-r2`)

| Frozen artifact | SHA-256 |
| --- | --- |
| `source-manifest.json` (`3,580` entries) | `76866ACBA01CBDB3AF059896802F90D4DEC8016A72F5959A364338F2726B8A51` |
| `frozen-binaries.json` | `3495CBA85B1880620E9A7201ABC608A36550A149DCA94498FD92DB8996C35267` |
| `Moniqi.Practice.dll` | `8112900861055DAAC8088D6109838C24348889E2448E377842F3FF6E9DF1CBF5` |
| `AnoMech.Relay.dll` | `70CB8D74B1E35D96CCDF6CF776039B31768FDADCAF4E1BBCCB1D1A077A7B9E0A` |
| `dist/PracticeConsole/Moniqi.Practice.zip` | `FBA20D80AE6406E26BCD9810976E9CCF4D2031F83063946937BE1ABC505FD9F5` |
| `dist/Moniqi.Practice-legacy-console.zip` | `990A85683F497B4DD13D84EEB1E889CD788F51D629955F57E9E9DFC715AC8115` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `EE510632AA6D2C700991B2BE7C9F2DFE24DD8658807C11E257C2C0A97DDFBBB6` |
| `dist/Moniqi-Practice-Windows.zip` | `5149245FD346A130754CA0EC7205F4FFD3135B9FFFE332BD93D8CB82FD29486D` |
| `dist/practice-updates/2026.11.25.0000.0000.json` | `6B962733984066DB2DD11A7811CE0F0FC5B4FEECA3B519090ECD97C8D8511CD7` |
| `test-hosts/anomech-tests/AnoMech.Tests.dll` | `CBC5ABDF5FFF1BB4403D7F765B3FA76D1BAD2E3FDAB56CAC0782A033A8302735` |
| `test-hosts/bridge-tests/ControlBridgeTests.dll` | `BDA7FD2B0FFDD62EC99C7EE0AF25CD7ABC20FD905992A14558FD7B6C0CC36E34` |
| `test-hosts/client-tests/ControlClientTests.exe` | `8E51FCE87232BC4157F18039AE30D9312A26AD97D12628550411E9D05C71F198` |

### Historical all-jobs, overlays and logs checkpoint (`2026-12-13` JST, SUPERSEDED)

**BUILT / TARGETED OFFLINE VERIFIED / NOT ACCEPTED**

### Changes and distribution

Dragonsong updates cover job facing in P2, P3 and P5 and P6 plume tank assignments. Eden changes cover party and player combat, positioning and the Usurper sequence. The console changes include overlay connections, local meter pages, MiniParse subscriptions and run history comparisons. Last-run data and the shared report contract changed together.

Console revision `639327338057506464` supersedes `639327322456666382`. The legacy carrier revision is `639327338057506463`. Plugin build ID `fddc1eb0-0cba-4cec-a875-78caeeeac12a`. The console descriptor matched currentConsoleRelease. All 18 local files in PracticeConsole, Moniqi-Practice-Windows.zip and practice-updates matched the frozen distribution after copying. Historical feed packages and the separate top-level legacy ZIP were left in place.

Archive `F:\MoniqiBuilds\AllJobsOverlayLogsPrep20261213-a1f8d518` includes the prior distribution in pre-update, the original product inputs in final, the first run in p0-589289afa4314c7ebdcf5f8427bf071d, and the second test freeze and merged results in retry-plan. The product manifest has 6,221 entries and 34 differences from the P5 baseline. The only subsequent source change before the final source check was CombatViperRotationTests.cs. The handoff edit follows that check.

### Verification scope

First jobs run, 152 results by individual TRX outcome, 115 passed, 4 failed on VICEWINDER / 34620 and 33 skipped for missing CN SqPack metadata. The initial runner stopped collecting jobs method names after the failure. Its five missing-method diagnostics are accounted for in the TRX. The test-only update supplies offline Viper range metadata. The rebuilt host had 12 warnings and zero errors. Both runtime hosts used the same packaged plugin and relay DLLs. The isolated Viper check passed at levels 70, 80, 90 and 100 before repeating all 152 jobs cases with the same filter and read-only `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack`.

Only jobs was replaced in the merged results. The other groups retain first-freeze evidence. All 411 merged .NET cases passed with zero failures and zero skips. The four Viper prechecks are excluded from the total. One test host ran at a time with `NUnit.NumberOfTestWorkers=0`. Each row below includes the exact filter and TRX SHA-256.

- dragonsong (50 passed, 0 failed, 0 skipped) `FullyQualifiedName~DragonsongJobMechanicFacingTests|FullyQualifiedName~DragonsongP6PlumeTankSeatTests|FullyQualifiedName~DragonsongP6PlumeSupportPlanTests` · `24FAAA8F8CB0E81085A5C235B9BD780ED004DE5B9851FE4F9A26F8DEA693691B`
- eden (61 passed, 0 failed, 0 skipped) `FullyQualifiedName~FruJobMechanicsAuditTests|FullyQualifiedName~FruMeleeRecoveryTests|FullyQualifiedName~FruIceStormSteeringTests|FullyQualifiedName~FruP3OracleRouteTests` · `96BCD820DD48A1ED6B4009D7DD6CFC873901073100817BCEBE65CEB23A57521E`
- jobs (152 passed, 0 failed, 0 skipped) `FullyQualifiedName~CombatAllJobsBridgeTests|FullyQualifiedName~DragonsongPlayerPolicy|FullyQualifiedName~Selected90GenericPolicy|FullyQualifiedName~Selected90ScholarUsesSlidecastBudget|FullyQualifiedName~CombatNpcRecoveryPolicyTests|FullyQualifiedName~CombatWeaponHitRecoveryPolicyTests|FullyQualifiedName~AllJobsSettleOneDiscreteHitAndDoNotRepeat|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~PeriodicDamageUsesOneDrawPerAppliedTick|FullyQualifiedName~AutoNumbersFlagsHpAndConfirmedCounterUseOneIndependentRoll|FullyQualifiedName~CombatJobModelBridgeTests.EdenReaperProjectsThePvePerfectioStatusOnlyInItsOwnProfile|FullyQualifiedName~CombatJobModelBridgeTests.EdenDelayedRangedFillerRechecksTheLiveMeleeCombo|FullyQualifiedName~CombatJobModelBridgeTests.EdenDancerRecoversAnUnaffordableDawnAndResolvesTransformedSaber|FullyQualifiedName~CombatJobModelBridgeTests.EdenSummonerOnlyHoldsDemiForAnAdmittedPrimalOrRite|FullyQualifiedName~CombatJobModelBridgeTests.ViperCoilOnlyOpensItsOwnLevelSyncedFollowUps` · `C7E7DF077D638BDE6B98B76837B3EF69EFF06DE84DCD036154B15CD04ECC02D4`
- report (22 passed, 0 failed, 0 skipped) `FullyQualifiedName~LastRunTests|FullyQualifiedName~LastRunLogTests|FullyQualifiedName~RunReportWireTests` · `C21093B44FC55C59AC2458F98D33CC88A27DEFFAE5F456F64B88E01763692E86`
- logs (6 passed, 0 failed, 0 skipped) `FullyQualifiedName~Moniqi.Desktop.ConsoleWindow` · `8A99494CEC128F5FA9C8D12B4796A71EEEA857DEA09CAD430D75C741986CFFB5`
- bridge (120 passed, 0 failed, 0 skipped) `Unfiltered` · `0DE8E5041C8DBE82324572B6839E8949052D0152F905D2D683035D4D75CA784C`
- viper (4 passed, 0 failed, 0 skipped) `FullyQualifiedName~CombatJobModelBridgeTests.ViperCoilOnlyOpensItsOwnLevelSyncedFollowUps` · `1F73935CFCC02415998D4D02B57DFD68A8B0FE8DAAFED9B71ABE416B66B93580`

P6 tank seats passed 19 cases including all 16 tank pairs, with 18 support plan and 13 facing cases. Eden passed 30 audit, 17 melee recovery, 6 Ice Storm and 8 Oracle route cases. FirstCyclonicWithDrivenSummonerSurvivesConfirmedHits passed for (1079,40149,1) and (1077,40147,2). Jobs includes five Eden recovery cases and all 84 NumericHit aliases from HitCases across 21 jobs and four critical/direct combinations. The shared bridge fixture does not establish full-duty DPS or completion.

`node --test --test-reporter=tap --test-concurrency=1 Tools/encounter-validation/test-act-overlays.cjs` passed 31 tests with zero failures or skips. `Loopback.exe --approved` passed five checks covering kagerou, Skyline, Ember, faceroll and Cactbot Xephero DPS. The real ActMiniParse source served legacy and subscription clients with isolated discovery and synthetic files. The probe replayed the subscription extracted from the local faceroll page. Logs used the linked statistics code and isolated history. No browser rendering, full core run, live game, installed ACT, user installation update or external distribution was performed.

### SHA-256 inventory

- baseline/source-identities.json `4C216A2865188AADEBBE77483F07951C2E87A5A8FB50F38D2ADA7156120B3DF2`
- final/source-identities.json `9CAE7D04BC9534CD8522A0B427CB15DB6FA217378A8F9B7AE14259D453F9B0AB`
- final/binaries.json `5F57C09C01B3E07F6919CFDE3D7326B7D7E51397939585F3E33204B0B0629CD1`
- source-identities.json `B5828CC69037741D8C59311A37FDEA7499CE0C7408C89972CF182ECA50AA6070`
- delta.json `EE02AE56E67356CE84DDA8C43CB4C044DE3B307AB70F2A2045C4B95039ED6009`
- freeze.json `B526187397F7632E015481F894F478ADEF7402E52E2C5FBA01A545D48189F8B0`
- pre-update.sha256 `D49F724E34E39F554DF76F3A07FEFE12892C56D40F22D9CCEC19E533C114429D`
- retry-plan/frozen.json `88284A6BFED4946A7CEED08ECE13D078226E5580E232EC4602E22B6D573499CF`
- retry-plan/receipts.json `B9A77E443462B9A0DEEAAC1E42B92BEDE740CE0D627FAB898AE3E5B2D63779EB`
- retry-plan/merged.csv `FACF8A1036FA404C324515B6E024CDFAD078C95DA24D1CA051C78F56177205D0`
- final/dist/Moniqi-Practice-Windows.zip `2A3CF326BDA38FF78E3140E53A1C1D6700334BBB0DDF72FFC0B95BCD9EDF2031`
- final/dist/PracticeConsole/MoniqiConsole.exe `D4ED399AE68B578057705059D3DBAED0F663C6BE3F7FFCE30DAD6B6FC7349B7F`
- final/dist/PracticeConsole/Moniqi.Practice.zip `13583CD467B57DA90FC550E8CB3CE0964CD5C43F61E54CEAF5CB1A9B0383ED83`
- final/stage/single-path-candidate/Moniqi.Practice.dll `4E56CDA97421AE886E1D33F745FD9BE41EFCB4AA2C7C1959D0ADC91598F3F9F1`
- final/stage/single-path-candidate/AnoMech.Relay.dll `FBEEF18BBB6369315AB9DBAB67281E004054CA76431691A2D168E182CC80F8D5`
- final/dist/practice-updates/2026.11.25.0000.0000.json `46094357D9CCA88A49F14DBC1929957A7AEA0468737A7591FAB7E1AE87B1F94A`
- First run jobs/result.trx `4E800C2385CBE4908FCC84C3329F3FE4960B8DF42977EE51C2E92FC2D9B4FB70`
- First run overlay.log `8BB2137849FA4C8BAF5B26657926BCF774D0AC7BB7FF72B9F31213BCC77ECEF2`
- First run loopback.log `B450CE5E669EC4A18E6A0DDFBC7747B663C44FDFB98FE190B592B53F011CEAC5`

### Historical Dragonsong P5 local package (2026-12-13 JST, BUILT / UNTESTED / NOT ACCEPTED)

#### Scope and evidence

The reported Scholar death at 13:02:05.618 on December 13 occurred during Dragon's Gaze in Death of the Heavens. A targeted heal can change facing after the initial turn at GazeAt minus 0.4 seconds. The strategy now supports a second turn for living AI-enabled party NPCs only. The scenario requests it immediately before the eye and Thordan casts when the phase is P5 and both SourceOwnsActions and SourceOwnsP1Support are true. The initial turn remains unchanged. At user request, no automated tests or field runs were executed for this build. No filters or counts apply. The cause, survival and full clear remain unverified.

The baseline is the frozen EdenPrep20261213-eb3913df source manifest, SHA-256 `0A09F9879C183C75686ECBE6632EBCAB1EEE11B7D7866E18C2DBD4076C84C8EA`. Both preparation backup files already contained the changes. The reconstructed previous files in `eden-reconstructed` match both Eden hashes. `p5.diff` records the exact two source changes. `delta.json` also identifies the intervening handoff edit. All 6,214 manifest entries matched after compilation, before this documentation update.

#### Local distribution and archive

Revision `639327322456666382` supersedes `639327010618814288` at version `0.8.6.0`, plugin build ID `c0bf129d-066c-4449-b3a4-dcf21968e99a`. The console descriptor matches `currentConsoleRelease`. Release compilation produced zero errors and four warnings (three CS8602 and one CS8632). The isolated 15.0.4.2 framework archive and hash list matched the previous release descriptor.

All 18 distributed files under `E:\moniqi\Builds` matched the frozen hashes across `PracticeConsole`, `Moniqi-Practice-Windows.zip` and `practice-updates`. Direct EXE replacement was denied. The previous EXE remains beside the new one as `MoniqiConsole.exe.639327010618814288.bak`. Historical feed packages were retained. The legacy payload is in the feed and archive. The separate top-level legacy ZIP was outside this update. No installation, desktop, game or process changes were made. Disk identity does not establish a loaded revision.

`F:\MoniqiBuilds\DragonsongP5Prep20261213-a1f8d518` contains `pre-update`, `pre-update.sha256`, `final\dist`, build logs, source manifests and `freeze.json`.

| Artifact | SHA-256 |
| --- | --- |
| Source manifest | `4C216A2865188AADEBBE77483F07951C2E87A5A8FB50F38D2ADA7156120B3DF2` |
| Plugin DLL | `CD6DA8E172FACD7CED6BD2407DD318082908FCB2E1B7D2CD53528B4947FE568F` |
| Frozen inventory | `7153E812A202556D9AA784BCDE29EC421C14CB0D0A3192ED9DA81B3A99DC0632` |
| PracticeConsole/Moniqi.Practice.zip | `89195345346C7A4F10A23C121875EE371DDADFAF6974B13BC3E9C6D3B9DB7CBB` |
| PracticeConsole/MoniqiConsole.exe | `BCDF043AC0703049F04DE4AD981E68DF97DAC32E9841A4F285979B89F0BCF858` |
| practice-updates/2026.11.25.0000.0000.json | `B76294A5F1A10755AFBAAB101099A75AD20B8537B62D39ED4FC62690E6791655` |
| Moniqi-Practice-Windows.zip | `A3EE8FB0FC40016008C63833EB288F50D9CB8B7E2960FF373C893EBA330E83FC` |

### Historical Eden local package (2026-12-13 JST, BUILT / UNTESTED / NOT ACCEPTED)

No automated tests or in-game runs were performed for this revision at the user's request. Neither first-mechanic survival nor a full-duty clear has been established. Earlier package results do not cover these changes.

#### Encounter and combat changes

- Eden P1–P5 limits automatic returns to melee range to designated safe windows. P2.5 adds storm avoidance margin for the controlled character. P3 adjusts facing before the stun. NPCs that spawn late join combat already in progress.
- Party changes address Dancer actions while moving, Ninja and Reaper returns to melee range, and Dancer and Summoner action selection. The Eden level 100 recorded party profile adds the missing Reaper status mapping for `3860`.
- Automated Reaper defers action `36973` for 3.25 seconds after rejection so other actions can be selected.

#### Practice login and packaging

Before offline quick start, practice login can select a newer bundled revision even at the same plugin version. This requires an existing installation, the default update source, no explicit package override, an exact game version, matching executable and keepalive reference hashes, a valid bundled ZIP hash and a strictly higher revision. The normal installer retains its lock, downgrade protection and post-install checks. Equal revisions with different package hashes are rejected. Custom sources and manual update checks retain their existing paths.

The previous production descriptor recorded revision `639327001271160557` versus installed revision `639326932202429762`, both `0.8.6.0`. These are historical disk records, not the identity of the next package or proof of the loaded plugin. Both desktop practice shortcuts pointed to `BriefingFinal20261213` at review time. They remain unchanged. Use the project launcher for the new console.

The runtime and console compiled with zero errors and four nullable warnings (three CS8602 and one CS8632). The project launchers use `E:\moniqi\Builds\PracticeConsole\MoniqiConsole.exe`. The bundled plugin, Windows ZIP, legacy ZIP and `practice-updates` were published under `E:\moniqi\Builds`. The console build descriptor and published `currentConsoleRelease` carry revision `639327010618814288`, above both previous revisions, with plugin build ID `bd750dee-5ab2-4599-a7dd-d51a7147eeab`. The installed profile, running applications and desktop shortcuts were left untouched. Login and plugin replacement remain unverified.

`F:\MoniqiBuilds\EdenPrep20261213-eb3913df` contains `final\dist`, `pre-update`, `source-identities.json` and `freeze.json`. The source manifest predates this post-build documentation edit. No test filters or counts apply to this build.

| Artifact | SHA-256 |
| --- | --- |
| Source manifest | `0A09F9879C183C75686ECBE6632EBCAB1EEE11B7D7866E18C2DBD4076C84C8EA` |
| Console EXE | `CFD82997F6784FD455C285A08A5ADBE14DBB9F36938A02D0C0895510B4424817` |
| Plugin ZIP | `3324999CF2659AEC56578373C79EACFE3A4CCC3B78F5B802D12FFDC689462F2F` |
| Windows ZIP | `68C95FF863FE853A16E05A067A4402BFCCC7D36C8E8D0DFF3CD9EAFD1415097A` |

### Previous local package (2026-12-13 JST, BUILT ONLY, UNTESTED)

Last-run reports add up to 64 copied log entries and `logsTruncated`. Older reports default to empty logs. Status polls can acknowledge a cached run. Oversized replies shed log entries before the 256 KiB limit. Local frame handling now delegates to `PullCountdown.FrameStep`, holds BGM only for dropped time and registers the countdown draw callback for the UI lifetime. The package includes the Dragonsong opening, multiplayer, Viper, run logs and desktop changes. Runtime and desktop builds completed with zero errors and four nullable warnings. No automated tests, application launches or in-game checks were performed for this package.

The local launchers still point to `E:\moniqi\Builds\PracticeConsole\MoniqiConsole.exe`. The console, bundled plugin, release archives and update feed were refreshed from `F:\MoniqiBuilds\RunLogsPrep20261213-c3724e21\final\dist`. The immediate backup is in the sibling `pre-update` directory. The running console and installed game files were left untouched.

The separate `PictomancerFix20261213` core run was stopped at user request before completion. Its standalone Pictomancer case passed 1/1. `ActDesktopFinal20261213` passed its own 13 Node cases and 29 update checks. Neither archive covers this working tree. Actual Dragonsong equipment supplies its own hit attributes, superseding the historical preset floor below.

### Previous local candidate (`2026-12-13` — `BriefingFinal20261213`)

### Frozen product and test scope

`F:/MoniqiBuilds/BriefingFinal20261213/` was frozen at `2026-12-13T02:27:42.9448333+09:00`. Local delivery only. No installed files, root launcher or game session changed. No publication or live multiplayer acceptance. The shared controller negotiates briefing and last-run snapshots independently. Briefing defaults off and remains available in rooms. ACT retains the live meter and identifies remote human seats as peers without exposing character names or bot controls.

The release ZIP contains the runtime and relay library from the test build. Both match the DLLs beside `AnoMech.Tests.dll` byte for byte. Independent staging builds had different MVIDs and different relay PDB paths. Method IL digests matched across 39,159 runtime and 562 relay methods. See `compare.log`, `il.log` and `host-il.log` for the separate host publish. `verify.log` records nested archive, dependency, metadata and embedded ACT checks. Keep adjacent files with each executable. Existing relays can forward both payloads unchanged. Use matching clients. The optional win-x64 host requires .NET 10 and is distributed separately from the desktop ZIP.

| Frozen file or evidence | SHA-256 |
| --- | --- |
| `source-identities.json` | `DA6B6158C052B05F460C96EA36E2A5A05293FCD2BB0B2A9C1C9DDB175DDCB62F` |
| `binaries.json` | `294047B7C6ED8187B59B90EECF52F6E41E24379C0B123B153A73C8A4F9ABCA64` |
| `dist/PracticeConsole/MoniqiConsole.exe` | `2A538BC28D1D7D3D30B2C89A8456F0F9A7025312B2AB148581E702532B14CCD1` |
| `dist/Moniqi-Practice-Windows.zip` | `E473F18DC5EB7F44404134E5C6DECEDEF3A7AD463646E90BDCD2E617E8027462` |
| `inner/Moniqi.Practice.dll` | `0E1630D00DFFA4FB3A4870A83ED037F692A0C46B720820EC55AB98785274F43E` |
| `inner/AnoMech.Relay.dll` | `9481D21DDEC65CE88F497A3CB4860E57B41D7C1B1BE0CE553304B2F4D81BF3DB` |
| `relay-host/AnoMech.Relay.Host.exe` | `759A1480BAF9404C61C03C9D027D59F7039FA38330441E111BA70E765B618502` |
| `core-recheck/filter.txt` | `7728F141EAC78C650931DE2B4BC87125B68EDF2C02848B657409E049D1FFF7A8` |
| `focused.filter` | `57A58FDD807EBBC032DC697F6CFA67471C19ED2C09D3616723CFE9A1CA68CB22` |
| `candidate.json` | `610FC6E9D5A678FB6017B3776CDD040B45CDB5DE04CBC56B573C7950130CA137` |
| `artifacts/bin/AnoMech.Relay.Tests/release/AnoMech.Relay.Tests.dll` | `FAE6DDA42ABDB5A8ED38C0F5010AB24BC8CD1EDA4463D068E276EBC019472600` |
| `artifacts/bin/AnoMech.Tests/release/AnoMech.Tests.dll` | `857C0CE714D9ACED26E2D0B4D455B6CB5FFC0DA7118792BD792DD3A9E76E38B2` |
| `artifacts/bin/ControlBridgeTests/release/ControlBridgeTests.dll` | `DE9E914F3FD4BB69938B9706064E3AF5BDCB1C76548AD5EA090A7E7F791B35BC` |
| `artifacts/bin/ControlClientTests/release/ControlClientTests.dll` | `A413BD7DA17E3A116C0E925F0162E42F4FA1D1E113EFB0EE04FA1E7724758BEB` |

### Serial regression on the frozen binaries

The first core run in `core/` was stopped after 244 passes, 0 failures and 29 skips. The installed CN data variable was missing, including for Black Mage cases. With `MONIQI_INSTALLED_CN_SQPACK=D:\ffxivsd\ff14_sd\game\sqpack` read-only, the complete `Tools/encounter-validation/test-encounter-core.ps1` rerun in `core-recheck/` took 19m08s. Both filter files have identical SHA-256. Assertions and assembly paths were unchanged. Only one testhost ran at a time with `NUnit.NumberOfTestWorkers=0`.

Each completed row below had zero failures and zero skips. Scopes can overlap. `candidate.json` records exact filters, TRX and log hashes.

| Scope | Passed | Selection and evidence |
| --- | ---: | --- |
| Encounter core | 522 | `core-recheck/filter.txt`, `core-recheck/encounter-core.trx` |
| ControlBridgeTests | 120 | Unfiltered `results/bridge.trx` |
| ControlClientTests | 68 | Unfiltered `client-test.log` |
| Focused runtime | 257 | `focused.filter`, `results/focused.trx` |
| Relay tests | 67 | Unfiltered `results/relay.trx` |
| ACT overlays | 8 | Entire `test-act-overlays.cjs`, `act.log` |
| Isolated update checks | 29 | Entire `verify-practice-update-check.ps1`, `update.log` |
| Read-only loader checks | 14 | Entire `Check-PracticeLoader.ps1`, `loader.log` |

<details><summary>Exact core and focused filters, respectively</summary>

```text
FullyQualifiedName~IndependentArenaRunsTheSelectedBardThroughItsSongCycle|FullyQualifiedName~SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach|FullyQualifiedName~NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition|FullyQualifiedName~PartyCastObservesDisplacementWithoutNavigation|FullyQualifiedName~ManualHealerRestoresHealthToTheChosenPartyMember|FullyQualifiedName~ManualJobDamagesTheOriginalBoss|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling|FullyQualifiedName~EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines|FullyQualifiedName~CombatDsrLeyLinesTests|FullyQualifiedName~BlackMageBanksEarnedPolyglotForAReachableWindowWithoutLosingAGcd|FullyQualifiedName~BlackMageUsesTheIceParadoxWeaveBeforeSpendingFirestarter|FullyQualifiedName~BlackMageUsesTheLastAmplifierWeaveAndSpendsItsEarnedAttackBeforeRelease|FullyQualifiedName~BlackMageCarriesOneLeyLinesChargeIntoReachableRaidBuffs|FullyQualifiedName~BlackMagePrefersFireOverAtMostTwoThunderTicksWhenItCanLand|FullyQualifiedName~TwoMinutePartyBuffRespectsTheNextWindowAndTheCurrentTargetDeadline|FullyQualifiedName~ReaperUsesReadyGluttonyInTheSameSoulWeaveAcrossTargets|FullyQualifiedName~SamuraiUsesCurrentFukaRecastAndKeepsFullSenDuringForcedMovement|FullyQualifiedName~SamuraiRestoresFugetsuWhenGetsuOutlastsItsBuff|FullyQualifiedName~BlackMageCanWeaveAnInstantIceEntryAfterSpendingItsFireAndManafont|FullyQualifiedName~ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave|FullyQualifiedName~BlackMagePreparesAnInstantWhenScheduledTravelCutsTheNextFireCast|FullyQualifiedName~SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel|FullyQualifiedName~BlackMageUsesFirestarterForAMovingGcdThatWouldOtherwiseBeEmpty|FullyQualifiedName~SamuraiSpendsExistingTendoBeforeUsingAnotherMeikyoCharge|FullyQualifiedName~SamuraiUsesTwoSenToEarnShohaWhenMidareCannotLand|FullyQualifiedName~BlackMageUsesAmplifierDuringDowntimeOnlyWithRoomForNaturalStacks|FullyQualifiedName~DancerCanSpendOnlyOneDawnPerTechnicalFinish|FullyQualifiedName~DancerTwoTargetFillerRespectsTheActiveCombo|FullyQualifiedName~DancerSpendsEitherEarnedProcBeforeAnOrdinaryComboButton|FullyQualifiedName~OrdinaryMeleeAndDanceCombosFollowTheJobAcrossTargets|FullyQualifiedName~MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry|FullyQualifiedName~ContinuousP5KeepsTheGaugeEarnedInRescue|FullyQualifiedName~LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan|FullyQualifiedName~EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint|FullyQualifiedName~EquippedFollowUpConsumesItsVisibleGrantOnOriginal|FullyQualifiedName~EquippedDefenseReachesItsRecipientAndExpires|FullyQualifiedName~EquippedAlternateUsesItsOwnRepeatedAttacks|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak|FullyQualifiedName~PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora|FullyQualifiedName~ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady|FullyQualifiedName~CombatPositionalTests|FullyQualifiedName~PositionalPotencyRequiresTheRealComboForItsComboTier|FullyQualifiedName~FangAndClawGetsItsFlankPotencyWithoutAPose|FullyQualifiedName~Ninja90UsesTrickFromEitherSideWithoutSpendingTrueNorth|FullyQualifiedName~P1DragoonKeepsTrueNorthAndLandsTheRearComboFromTheFront|FullyQualifiedName~SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence|FullyQualifiedName~CnConditionalPotenciesReachNativeHpWithoutChangingPriorContracts|FullyQualifiedName~CnConditionalReaperKeepsEnhancementSeparateFromBase|FullyQualifiedName~WhiteMageSpendsRipeLilyOnlyInOwnedAttackSlots|FullyQualifiedName~WhiteMageUsesEarnedGlareChargesInAnyAttackWindow|FullyQualifiedName~CombatAttributeTimelineTests|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~DirectHealAmountCriticalFlagAndConfirmedHealthAgree|FullyQualifiedName~ConfirmedEnemyDamageTests|FullyQualifiedName~NpcHealingClosedLoopTests|FullyQualifiedName~OwnedShieldIncomingIntegrationTests|FullyQualifiedName~NativeHealerBarrierTests|FullyQualifiedName~NativePercentBarrierTests|FullyQualifiedName~DragonsongAudioMotionTests|FullyQualifiedName~DragonsongPhaseEndingTests|FullyQualifiedName~FruPresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~BgmPlaybackReadbackTests|FullyQualifiedName~OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots|FullyQualifiedName~AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext|FullyQualifiedName~JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot|FullyQualifiedName~FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses|FullyQualifiedName~RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits|FullyQualifiedName~PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow|FullyQualifiedName~EquippedKitWeaponUsesOneClockAndDebitsOnlyItsCurrentOriginal|FullyQualifiedName~EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss|FullyQualifiedName~CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime|FullyQualifiedName~EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss|FullyQualifiedName~AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments|FullyQualifiedName~SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps|FullyQualifiedName~EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton|FullyQualifiedName~EquippedDancerCompletesPresentedStepsAndHitsBothOriginals|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle|FullyQualifiedName~SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah|FullyQualifiedName~BothCrystallizeWingsConsumeBarriersAndHealthAtImpact|FullyQualifiedName~HallowedWingsHitsOnlyItsHalfAfterTheTankDrag|FullyQualifiedName~SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn|FullyQualifiedName~BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn|FullyQualifiedName~CombatNavigationActionTests|FullyQualifiedName~ManualDragoonSurvivesCrystalRays|FullyQualifiedName~EdenBoundaryChecksDancersClientContact|FullyQualifiedName~AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps|FullyQualifiedName~BlastburnEndsTheApproachWhenItDisplacesThePlayer|FullyQualifiedName~AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet
```

```text
FullyQualifiedName~LastRunTests|FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~EncounterBriefingTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~HostRoomTests|FullyQualifiedName~RelayClientTests|FullyQualifiedName~RelayGroupsTests|FullyQualifiedName~RelayLoopbackTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~TataruPartyAppearanceTests|FullyQualifiedName~PracticePresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~OrdinaryDragonsongTeachingFollowsBothLiveSlashMarks|FullyQualifiedName~DragonsongP7ScenarioTests|FullyQualifiedName~DragonsongP7ProgressionTests|FullyQualifiedName~DsrP7TransitionTests|FullyQualifiedName~NpcControlServiceTests
```
</details>

The two replay deaths and interrupted broad preflight are documented below and preserved in `historical/`. They remain unresolved on the baseline and preview. The focused selection does not establish full replay coverage or ordinary room survival.

### Post-freeze test harness and documentation only (2026-12-13 JST)

The frozen `Tools/encounter-validation/test-act-party.ps1` SHA-256 `E3FEF8D487D6123D44AFF767702CEDB8B05010B05B02E6639023040C91CFAF81` failed before assertions on both shells due to `GetMethod` overload selection (`party.log`, `party-pwsh.log`). A compatibility copy passed. The repository correction adds only two explicit `[Reflection.BindingFlags]` casts. SHA-256 `0043AA64F873933F3B137760ECBD1D00E554D8FD99C35BC6D791E02237754CB9` passed the party and preset assertions against the frozen console on Windows PowerShell and PowerShell 7. Both `party-repo-powershell.exe.log` and `party-repo-pwsh.exe.log` have SHA-256 `20BCAB23EA52764BD2B6F90D38ECF36BFF017E1DAB19032069D29F57B8856F54`.

Only this script was rerun after correction. All preceding regression counts apply to the original source and binary manifests. `frozen-test-act-party.ps1` and `frozen-DEVELOPMENT-HANDOFF.md` preserve both originals. `drift.json` records the separate working-tree comparison including this documentation update.

### Historical integration preview (2026-12-13, JST, unfrozen)

- Working directory `F:/MoniqiBuilds/BriefingLocal20261213-5243d1e0/`. The preceding release remains the last frozen baseline. No installation or game session was changed. These checks cover only the binaries listed here.
- `tests/bin/AnoMech.Tests/release/AnoMech.Tests.dll` SHA-256 `26E12764F7E0B0E57403A2D4208BEBEEC050FCC63FA4679A4A3D6667F889486B`. Filter `FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~PracticePresentationTests|FullyQualifiedName~LastRunTests|FullyQualifiedName~Multiplayer.ProtocolTests` ran 55 tests (10 briefing, 42 teaching, 3 presentation). `LastRunTests` was absent and `Multiplayer.ProtocolTests` matched none. Separate filter `FullyQualifiedName~AnoMech.Tests.ProtocolTests` ran 5 tests. Both runs had 0 failures and 0 skips.
- `bridge/bin/ControlBridgeTests/release/ControlBridgeTests.dll` SHA-256 `BAECEC829F4E6834E01B127014F0608BB52661FA67D51FD6FFF22B243C86F361`. Filter `FullyQualifiedName~BriefingAndLastRunNegotiateIndependently` ran 1 test with 0 failures and 0 skips. `client/bin/ControlClientTests/release/ControlClientTests.dll` SHA-256 `EE69DC15BCEEA19E4D13B1EB176D711C13C3899D93CF47454590E45EBC365DBD` passed 68 checks without a filter.
- The initial Windows ZIP SHA-256 `7E22F4F5D80F76C9668E56938CE8F533EF666347E0A3742A244A818C3D4E805F` passed 29 isolated update checks and nested plugin hash verification. It predates shared-pipe polling and subsequent desktop edits. The superseding `preview2/Moniqi-Practice-Windows.zip` SHA-256 `555B29DE308FAB9CD6DA2D2FF121E9F65C5BA557780EEE1191F7D111433FAEC8` includes the shared-pipe fix and passed 29 isolated update checks, nested hash verification and ACT resource inspection. Rebuild before final verification.

#### Multiplayer preflight and historical failures (2026-12-13 JST)

- `tests4` broad selection in `multi4.filter` discovered 913 cases. The build owner stopped its testhost after noticing the full replay matrix. VSTest reported a host crash following that termination. `multi4.log` and `results/multi4.trx` are preserved unchanged with 16 passes and 2 failures before interruption. No completed broad-suite verdict. No evidence of a spontaneous game or relay crash.
- Checked the frozen ConsoleSimplify20261212 test and plugin DLLs against `candidate.json`. Replayed both names serially on that baseline and `tests4` with `(Name!~AfterAReset&Name~EveryBotPeerWalksWhereTheHostsAiSendsItsSeat&Name~Forsaken&Name~341&Name~flex)|(Name!~AfterAReset&Name~EveryBotPeerWalksWhereTheHostsAiSendsItsSeat&Name~Delta&Name~Standard)`. Both completed with 2 failed, 0 passed, 0 skipped each (`results/pair-baseline.trx`, `results/pair-tests4.trx`). Both passed the movement comparison before failing `DebugBotReplayTests.Verify` line 56 on nonempty deaths. Dancing Mad P2 Forsaken, Kroxy-Rinon 341 (melee flex) lost MainTank to Spellwave (47810) at 76.018425 s. The Omega Protocol P5 Delta, Standard lost MeleeDpsA to Oversampled Wave Cannon (31597) at 41.16621 s. Both failures predate this change. An earlier space-containing filter was rejected by NUnit and executed no cases.
- Neither catalog entry is exposed by `ProjectRoomDuty.All`. The three project room tests and three combat tests check routing, reset, phase progression, actions and meter agreement. Simulated room runs use immortality and cannot establish ordinary survival.
- Separate short selection `FullyQualifiedName~LastRunTests|FullyQualifiedName~MechanicBriefingTests|FullyQualifiedName~EncounterBriefingTests|FullyQualifiedName~ProtocolTests|FullyQualifiedName~HostRoomTests|FullyQualifiedName~RelayClientTests|FullyQualifiedName~RelayGroupsTests|FullyQualifiedName~RelayLoopbackTests|FullyQualifiedName~ProjectRoomDutyTests|FullyQualifiedName~RoomCombatTests|FullyQualifiedName~TataruPartyAppearanceTests|FullyQualifiedName~PracticePresentationTests|FullyQualifiedName~MechanicTeachingTests|FullyQualifiedName~OrdinaryDragonsongTeachingFollowsBothLiveSlashMarks` using `Native/Runtime/tests/AnoMech.Tests/test.runsettings` passed 146 (`tests4`), 148 (`tests5`) and 151 (`tests6`) with zero failures and skips in each. `tests6` includes 17 last-run, 10 network briefing, 5 encounter briefing (including first-wave P7 settlement and survivor teaching), 14 appearance/presentation tests and the peer actor mapping. This does not clear the replay failures or verify live ACT rendering.
- Standalone relay tests without a filter passed 67 with zero failures and skips. Twelve relay baseline files matched. The relay forwards opaque messages. New client briefing and settlement payloads require no relay upgrade. The separate win-x64 `relay-host/AnoMech.Relay.Host.exe` needs .NET 10 and its adjacent files. The desktop package ships the library only. `node --test Tools/encounter-validation/test-act-overlays.cjs` passed 7 with zero failures or skips.
- SHA-256 for `precheck-hashes.json` is 5DCA70CB1B2399B85FD1A3E9EAB2A42A3D31BAA8722C923443930BDA7B4A641C. `tests6` test DLL SHA-256 is EE145EE8FF071201F9302D0652EBDD72ECC78944D25A4581BF3847733E5F1BA4 and preflight AnoMech.dll SHA-256 is 3C149224DA0D5B06FA94B206D0334D75658A937A208F15EE78915FED73D271B3. Check source and package identities again after authorization before running core and bridge suites serially.

### 1.1 Historical baseline — Frozen Build & Regression Receipts (`2026-12-12T19:20:46+09:00`)
- **Build Directory**: `F:/MoniqiBuilds/ConsoleSimplify20261212/` (synced to workspace `Builds/PracticeConsole/`, `Builds/PracticeConsole-Next/`, `Builds/NativePractice/`, `Builds/practice-updates/`, `Builds/Moniqi-Practice-Windows.zip`, and `installedPlugins/Moniqi.Practice/0.8.6.0/`)
- **Identities (`ConsoleSimplify20261212/candidate.json`)**:
  - `sourceManifestSha256` (`6,202` files): `C95AE72427566174DDE421899569AF19E6FA5907FCB220C71A0CFEC635CDAFEC`
  - Single-path & installed `Moniqi.Practice.dll`: `6933286328B622088694016C7BA04E534378571A8727670A645E58B202E33390`
  - Test-paired `Moniqi.Practice.dll`: `B56C242CFD6A07AADCE2C407858000CB38042CE25172D00A4EA79334545301DE`
  - `AnoMech.Tests.dll`: `3FCD6BD20804B6693A0DB754833AB9FAEE7A96B2CFCBEE7211E0B284A8846DDE`
  - `MoniqiConsole.exe` (`Product: 塔塔露帮手`): `5A949E6582EB0030CA05BBE3E5D97A057D9B3681F0ABE0A203FD1F442B93792A`
  - `Moniqi.Practice.zip`: `F92801ADF0EA264D6A1C886A5FA990DF9A0721A4D01CB3DA2B6307D85AF4EBED`
  - `Moniqi-Practice-Windows.zip`: `C6BF1AABF978E67C3792173E196252C15CD491B04B429B428EA50790A09CE646`
- **Automated Verification Suites**:
  - **Shared Encounter Core (`Tools/encounter-validation/test-encounter-core.ps1`)**: **`522 / 522` passed** (`0` failures, `0` skips, `0` group gaps) against `D:\ffxivsd\ff14_sd\game\sqpack` (`ConsoleSimplify20261212/results-core/encounter-core.trx`).
  - **Focused Eden, Pictomancer, Red Mage, Summoner, Reaper & Raid-Buff Suite**: **`111 / 111` passed** (`0` failures, `0` skips; filter `FullyQualifiedName~Pictomancer|FullyQualifiedName~RedMage100ProjectsEarnedStatuses|FullyQualifiedName~SourceJobGaugeMirrorTests|FullyQualifiedName~CombatPersistentPetTests|FullyQualifiedName~DragonsongPersistentPetAiTests|FullyQualifiedName~SummonerEntryPreparationTests|FullyQualifiedName~AutomaticPlayerSummonerWithoutInnCarbuncle|FullyQualifiedName~ManualSummonerDealsDamageThroughItsOwnSolarBahamut|FullyQualifiedName~CombatRaidBurstPlannerTests|FullyQualifiedName~Level100TeamBuffProvidersReserve|FullyQualifiedName~ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal|FullyQualifiedName~CombatReaper`; `ConsoleSimplify20261212/results-focused/focused-eden-pct-smn.trx`).
  - **Control Bridge & IPC Protocol (`Tools/ControlBridgeTests/ControlBridgeTests.csproj`)**: **`119 / 119` passed** (`0` failures, `0` skips; `ConsoleSimplify20261212/results-bridge/control-bridge.trx`).
  - **Control Client Transport (`Tools/ControlClientTests/ControlClientTests.csproj`)**: **`66 / 66` passed** (`0` failures).
  - **Loader Safety Checks (`Tools/LoaderChecks/Check-PracticeLoader.ps1`)**: **`14 / 14` passed**.
  - *(Supersedes `2026-12-12` checkpoints `EdenPctFix20261212` `F6E1217D8F122A0EB275DD130F3887729476BC7243A84B681456EA3725D4CAE1`, `EdenP5LiveFix20261212` `F4F6123B144FC9252973E40196C40F554370641431C1F2BB9CAED6723C91CFE9`, `EdenP5Burst20261212` `DE53830776519FF6DB330A35522335861848F8C237C73E841CBEC01B93EF55AB`, `SummonerBuddy20261212` `18741331777F44AB6A8B779BC5F9156A321DD47F7203EE7E0395715B8E616A23`, and `2026-12-11` `TataruHelper20261211` `94CB43F95B42A33ADE87A55BE4AEBA81E5F8820B00197BA02CBDA65C9223D3C0`.)*

### 1.2 Summary of `2026-12-11` – `2026-12-12` Engineering Deliverables
1. **All-21-Job Fed + Full-Materia BiS Numerical Audit & Calibration (`Lv.70 i375`, `Lv.90 i605`, `Lv.100 i735`)**:
   - **Dragonsong (`Lv.90 i605`)**: Upgraded all under-melded jobs in `NpcCombatPresets.TryGet` (`SCH`, `BLM`, `BRD/MCH/DNC`, `MNK/SAM`, `NIN/VPR`, `SMN/RDM/PCT`) to full `21–22x` Grade X (`+36`) materia + HQ Raid Food budgets; added `CombatConfiguredPartyAttributes.FedPartyMaxHealth` (`composed.Vitality + min(260, baseline.Vitality * 10%)`) and `IBattleCharaProxy.TrySetDragonsongPlayerMaxHealth` + `PracticeJobOverride.EncounterMaxHealth` so both local player HUD and all 7 AI teammates enter at true fed+party BiS MaxHP (`62,077` Casters/Healers, `68,225..69,011` Melee/PhysRanged, `98,274..98,424` Tanks — within `0.15%` of `DragonsongFight.LoggedMaxHp`) and restore cleanly on exit; calibrated `ActualDsr` players to receive at least preset `(Crit, DH)`.
   - **Eden / FRU (`Lv.100 i735`)**: Upgraded all sub-i735 / under-melded profiles across `Sources/Encounters/Fru/party-100-v1.json` and `FruPartyProfile.cs` (`WHM`, `PLD`, `NIN`, `RPR`, `SCH` upgraded from Grade 3 `45999 +461` to Grade 4 Gemdraught `49238 +541`, `SMN` + `SummonerOwner`, `AST`, `SGE`, `MNK`, `WAR`, `GNB`, `BLM`, `PCT`, `MCH`, `BRD`, `SAM`, `VPR`), aligning every job to WD `146`, fed i735/i740 BiS main stat + 5% party bonus, full Grade XII (`+54`) materia budgets, and true fed HP (`149,131..149,191` / `161,601..164,391` / `234,145..236,252`).
   - **Weapon's Refrain / UWU (`Lv.70 i375`)**: Fixed `UwuJobStats.cs` missing `1.2m` trait multiplier on `23 BRD` and `31 MCH` (previously `1.0m`, `-16.7%` damage), and calibrated `Summoner` and `Viper` in `stat-frames-70-v1.json` to fed+melded i375 BiS.
2. **Elimination of `左右脑互博` (Conflicting Dual-Handler) Bugs & Dead Combat Remnants**:
   - Fixed `ClientCombatRuntime.OwnsJobState` (`ClientCombatPlayerModels.cs`) and `FruPartyCombat.OwnsPlayerJobState` so `UserActions.Tick` and `ResetHandler.OnScenarioStart` no longer run legacy `Jobs/*StateHandler.cs`, `TimedGaugeHandler`, or `ApplyStartingResources` on top of active Lv.100 Eden `CombatJobModelBridge` sessions.
   - Fixed `FruPartyCombat.OwnsAutomaticSwings` and `AdvanceModel` so manual Lv.100 Eden players swing through `RecordedEdenWeapon` (`AutoApplication100`) instead of falling back to legacy `AutoAttackHandler`.
   - Fixed `CombatDragonsongP1Offense.SelectUtility` (`offense != null`) so `LUCID_DREAMING` never overwrites an offensive oGCD weave; aligned NPC DRG `prioritizeThordanDragonActions` with Player DRG in `ClientCombatP1Offense.cs`; added `ObserveRecovery` GCD wakeup to `ClientCombatEdenDragoon.cs`; removed dead `PIERCING_TALON` (`90`) query in `CombatDragonsong90DragoonPlan.cs`.
   - Deleted dead `CombatBlmLogScript.cs` / `BlmLogScriptData.cs`, vestigial Lv.90 BLM branch in `CombatJobActionPolicy.cs`, and 100% unreachable pre-`CombatJobModelBridge` legacy fallbacks (`ClientCombatPlayerAdloquium.cs`, `CombatResolutionAdloquium.cs`, `HealerManaRules.cs`, `PlayerManaSettlement.cs`, `NpcManaRecovery.cs`, `NpcManaRecoveryController.cs`, and ~400 dead lines in `ClientCombatRuntime.cs`).
3. **Summoner Demi-Summon Native `Buddy.PetInfo` Sync, Caster Mobile Cast, RDM P6 Fix & FFXIV Console UI**:
   - Mirrored `UIState.Instance()->Buddy.PetInfo.Pet->DataId` (`10` Bahamut, `14` Phoenix, `46` Solar Bahamut, `23` Carbuncle) in `SourceJobGaugeMirror.cs` to satisfy `ffxiv_dx11.exe` `CheckSecondaryResources` (`SecondaryCostType 65 / 93 / 144`).
   - Added global AI `CasterAiMobileCast` (`desktopCasterMobileCast.v1`), unified DSR Lv.90 / Eden Lv.100 AI policies, fixed RDM `7527` melee-combo reset loop, whitelisted FC/Squadron/EXP buffs in `CombatAttributeReader.NonCombatStatus`, and rebuilt `MoniqiConsole.exe` with FFXIV cockpit themes.
4. **Workspace Reorganization & Documentation Hierarchy**:
   - Relocated shared Named Pipe v2 sources (`ControlContract.cs`, `ControlClient.cs` with `casterMobileCast` `CopySnapshot` fix, `ControlFraming.cs`, `GameConnectionDiagnostics.cs`, `LocalPipeSecurity.cs`) to `Native/Shared/ControlProtocol/`.
   - Purged retired Unity project folders, 17 retired pre-v0.8 `Native/*` subprojects, ~38 retired `Tools/*` prototype harnesses, 423 MB of duplicate `.NET SDK` installers, and ~210 historical rollback/candidate directories under `Builds/`.
5. **Tataru Branding ("塔塔露帮手") & Full Frontend/Parameter Overhaul (`TataruHelper20261211`)**:
   - Rebranded the desktop practice console to **塔塔露帮手** (`Product` / `AssemblyTitle` / window & overlay titles / `塔塔露帮手.cmd` / desktop shortcut `塔塔露帮手 · 副本练习.lnk`), keeping `MoniqiConsole.exe` binary compatibility.
   - Programmatically synthesized multi-resolution `Tools/PracticeConsole/TataruHelper.ico` (`16, 24, 32, 48, 64, 128, 256` px) and 24 official high-res (`_hr1.tex`) UI icons & Ultimate raid banners (`Tools/PracticeConsole/UiIcons/`) directly from installed CN `sqpack` textures (zero AI-generated art).
   - Added backward-compatible `desktopPracticeOptions.v1` IPC capability (`PracticeOptionsSnapshot`, `command.setPracticeOptions`, and `command.reset` returning active runs directly to arena `"ready"` state without zoning back to the inn), exposing live Simulation Clock Speed (`0.2x–3.0x` presets & slider), RNG Seed mode (`Random` vs `Fixed Seed` + 1-click active seed lock via `ScenarioSession.ActiveSeed`), Slidecast Tolerance Window (`0.00s–0.50s`), live Arena BGM mute/resume, Mechanic Pass/Fail overhead marks, Tactical Spectator Camera (toggle + distance + pitch), Strict Tank Mitigation checks, dynamic Eden `P1–P5` continuous practice unlock, 1-click 8-man party presets, live 8-seat HP & per-bot AI switches, synced BiS attribute panel, mistake/settlement telemetry review, customizable DPS floating overlay (opacity/compact/topmost), and advanced runtime/firewall switches (`SafeMode`, `OpenSimMenuOnInn`, `EnableEventLogging`).
6. **Two-Layer Summoner Pet Registration & Full Demi/Primal Lifecycle Fix (`2026-12-12` — `SummonerBuddy20261212`)**:
   - **Root Cause**: Entering Eden (`fru`) or non-DSR duties as Summoner bypassed `SummonerEntryPreparation` (`GameRuntimeControlAdapter.cs` previously gated inn auto-summon on `command.dutyId == "dragonsong"` only). When `25798 宝石兽召唤` was cast inside the contained arena (`ZoneControl.IsContained == true`), the spawned `SubKind == 2` Carbuncle (`0x4000FE09`) existed in `CharacterManager` (`LookupPetByOwnerObject`) while `UIState.Instance()->Buddy.PetInfo.Pet` remained `(EntityId = 0xE0000000, DataId = 0)` because server `PetInfo` packets are blocked. `SourceJobGaugeMirror.SyncSummonerBuddyPet` previously bailed out unless `buddy->EntityId == pet->EntityId && buddy->DataId is 23/10/14/46 && ModelCharaId == 411`, causing `ffxiv_dx11.exe` `ActionManager.CheckSecondaryResources` (`SecondaryCostType 143/66/92/116`, `[Pet + 0x0C] == 23`) to reject `36992 Summon Solar Bahamut` / `7427 Summon Bahamut` with `status=572` (`"没有召唤出召唤兽，无法发动"`) for the entire pull.
   - **Fix**:
     1. Expanded `GameRuntimeControlAdapter.cs` `SummonerEntryPreparation` to auto-summon Carbuncle (`25798`) in the inn before entering **any** duty whenever `player.ClassJob.RowId == 27 && player.Level >= 2 && !RegisteredCarbuncle(player.EntityId)`.
     2. Upgraded `SourceJobGaugeMirror` (`SyncSummonerBuddyPetBuffer` / `RestoreSummonerBuddyPetBuffer`), `UserActions.PresentJobGauge`, `ClientCombatRuntime.SynchronizePlayerModel`, `BattleCharas.PetCommandContext`, and `OwnedWorldCombatTransport.RegisteredCarbuncle` (`MirroredArenaBuddy`) so owned in-arena Summoner pets (`ModelCharaId` `411/1930/2620/3122/3123/3124/4038`) are adopted into `UIState.Buddy.PetInfo` (`EntityId`, vitals, `Order/Stance`, and `DataId` `23/46/10/14`, plus `ReturnSummon = 23` during Demi/Primal windows) even without a pre-existing inn Carbuncle, and restored byte-for-byte to the pre-lease `PetInfo` baseline on owner death/clear, practice-job restore, scenario restart, and session exit.
     3. Extended `CombatJobActionPolicy` Enkindle weave priority protection to Lv.100 `ENKINDLE_SOLAR_BAHAMUT` alongside `ENKINDLE_BAHAMUT` / `ENKINDLE_PHOENIX`, and verified the full 200s cold-start Lv.100 Summoner cycle (`25798 -> Solar Bahamut -> Titan II / Ifrit II / Garuda II -> Bahamut -> Three Primals -> 2nd Solar Bahamut -> Three Primals -> Phoenix`) with zero `status=572` rejections (`AutomaticPlayerSummonerWithoutInnCarbuncleExecutesFullDemiThreePrimalsBahamutAndPhoenixCycle`).
7. **Eden (`fru`) P5 Pandora Enrage DPS & 2-Minute Raid-Buff Alignment (`2026-12-12` — `EdenP5Burst20261212`)**:
   - **Root Cause**: On continuous `P4 -> P5` (`Stage=P4ThroughPandora`, `Seed=605846287`), a Summoner (`27`) party wiped to Pandora's `40328 Paradise Lost` enrage at `<1%` HP (`482k–637k` remaining out of `48,541,857`) while `RDM`, `BLM`, and `PCT` cleared on the same seed. Timeline audit identified three compounding losses:
     1. Lv.100 `SEARING_LIGHT` (`SMN`), `BROTHERHOOD` (`MNK`), `DIVINATION` (`AST`), and `BATTLE_LITANY` (`DRG`) were missing from `CombatRaidBurstPlanner.ReserveForWindow` in `CombatJobActionPolicy.cs`, causing Summoner's 120s `Searing Light` (`+5%` 8-man raid buff) to drift out of `Technical Finish + Arcane Circle` across P5 (`0 / 3` P5 uses aligned, losing `~600k–750k` raid rDPS), while Summoner's Grade 4 Gemdraught (`49237`, `+541 INT`) inherited Red Mage's post-Demi `126.9s` timestamp instead of snapshotting before `Solar Bahamut`.
     2. Under `xivintheshell`'s 60-FPS frame tax (`XIVMath.afterFpsTax(60, 2.48) = 149/60 = 2.4833s > 62 * 0.04s = 2.480s`) plus IEEE-754 single-precision `float` clock accumulation (`62 * 0.04f = 2.4799957f < 2.48f`), every 15.0s Summoner Demi window landed only `5 / 6` `Umbral/Astral Impulse / Fountain of Fire` GCDs (`6 * 2.52s = 15.12s > 15.00s`) and fell back to `310p Ruin III`s.
     3. D2 Reaper (`39`) entering P5 from P4 drifted its 2-minute `24385 Plentiful Harvest` (`1,000p`) -> `Enshroud` -> `24398 Communio` (`1,100p`) -> `36973 Perfectio` (`1,300p`) chain outside `Arcane Circle + Technical Finish` and could lose a delayed `24393 Gluttony` weave to the default `2,500ms` retry window.
   - **Fix**:
     1. Unified Lv.100 120s team-buff reservation (`CombatRaidBurstPlanner.ReserveForWindow` + `secondTargetIn <= 30s` multi-target hold + P4 `NeedsJointEnrageBurst` protection) across `PCT` (`STARRY_MUSE`), `SMN` (`SEARING_LIGHT`), `MNK` (`BROTHERHOOD`), `AST` (`DIVINATION`), and `DRG` (`BATTLE_LITANY`), added live active raid-buff detection (`1822 Technical Finish`, `2599 Arcane Circle`, `1221 Chain Stratagem`, `3849 Dokumori`) in `FruPlayerCombat` so drifted 4-minute windows trigger team buffs immediately, extended `FruPartyProfile.PartyBurstWindows` anchor detection to replaced `MNK/DRG/AST` seats, and enabled per-seat pre-burst Grade 4 Gemdraught scheduling (`SeatBurstWindowOpen`) for `SMN` and `MNK`.
     2. Calibrated `FruPartyProfile.Summoner` within the identical i735 Grade XII materia budget (`7,925` total substats) to the live-frame-latency-proof `2.44s` GCD BiS tier (`Det 1990 / SpS 880`, post-tax `2.450s`), added `1e-4` float tolerance in `CombatInputDecisionClock.Due` and `CombatJobActionPolicy.GcdRecoveredSinceUpdate`, prevented alternate mitigation weaves (`7560/7549/7535`) and late non-Demi weaves (`activeDemiLeft <= 2.7s`) from clipping Demi Impulses, promoted `Ruin IV` (`490p`) inside post-Demi raid buffs / before expiry / before enrage while blocking `< 4.2s`-to-enrage `0`-potency Primal pet summons, and synchronized leftover Primal pre-Demi GCDs and Demi high-potency oGCD nukes with imminent `partyBurst` windows.
     3. Extended Reaper's `24393 Gluttony` retry window (`5,500ms`), prioritized late-P5 `24385 Plentiful Harvest -> Enshroud -> 24398 Communio -> 36973 Perfectio` ahead of plain `TrySpendShroud` when `< 23s` remain (`latePandoraHarvestReady`) while protecting unspent `PERFECTIO_PARATA`, and replaced overcapping Enshroud `24378 Shadow of Death` slots (`remaining >= 12s`) with `1.5s` Shroud weaponskills.
8. **Pictomancer (`PCT`, Job 42) Multi-Stack Grant Preservation & Cast-Completion Synchronization (`2026-12-12` — `EdenPctFix20261212`)**:
   - **Root Cause**: During a live continuous `P1 -> P5` Pictomancer pull (`dalamud.log` `14:44:56`–`14:54:47`), Pictomancer suffered prolonged `38.5s / 51.2s / 76.6s` idle freezes in P4 and P5 (`[EdenPlayerInput] action=34653 status=572`). Trace analysis pinpointed `Tools/JobEngineBuild/headless/native-grants.ts` (`captureGrants`) overwriting a multi-stack buff's confirmed `grant.sequence` whenever a spender decremented stacks (`item.value !== next` on `3 -> 2` or `5 -> 4`). This caused two defects:
     1. Every stack-consuming spell with `applicationDelay > 0` (`HAMMER_STAMP` `1.38s` on `3680 HAMMER_TIME`, `STAR_PRISM` `1.25s` / `COMET_IN_BLACK` `1.87s` on `3688 HYPERPHANTASIA`, `BLIZZARD_IN_CYAN` `0.75s` on `3674 SUBTRACTIVE_PALETTE`) temporarily stripped the remaining stacks from `LocalPlayer->StatusManager` while the projectile was in flight.
     2. At `14:49:27.939` (end of P3), `34653 BLIZZARD_IN_CYAN` finished casting (`SUBTRACTIVE_PALETTE` `3 -> 2`) `0.276s` before `40293 Memory's End` (`忘却的此岸` at `14:49:28.215`) made Oracle untargetable during the `0.75s` projectile flight. Because the projectile never hit an eligible target, `ConfirmNativeInput` never ran for that sequence; `CombatJobModelBridge.SynchronizeJobState` (`Unconfirmed`) permanently hid untimed `3674 SUBTRACTIVE_PALETTE` from the native client while `PCTState` retained `SUBTRACTIVE_PALETTE = 2`, causing native `ActionManager.GetActionStatus(34653)` to reject AI `Blizzard in Cyan` with `status=572` and `FruPlayerCombat.AcceptPlayer` to reject manual `34650 Fire in Red` / `34683 Subtractive Palette` with `rejected=job-not-ready`.
   - **Fix**:
     1. Updated `captureGrants` (`Tools/JobEngineBuild/headless/native-grants.ts`) to record a new `grant` only when `next > item.value`, `game.gainStatus` was explicitly invoked, or the expiry timer changed/extended — preserving confirmed originating grants across all multi-stack consumptions (`SUBTRACTIVE_PALETTE`, `HAMMER_TIME`, `HYPERPHANTASIA`, `TRIPLECAST`, `MEIKYO_SHISUI`, `SOUL_REAVER`, `BUNSHIN`, `MAGICKED_SWORDPLAY`, `PERFECT_BALANCE`, `REQUIESCAT`) and rebuilt `Native/JobEngine/Generated/job-engine.js`.
     2. Added `painterCast` / `settlePainterCast` / `completedPainterInputs` across `Tools/JobEngineBuild/source-fixes.cjs`, `Tools/JobEngineBuild/headless/entry.ts`, `CombatJobModelBridge.cs`, and `CombatJobResurrection.cs` so Lv.100 `Pictomancer100` hard-cast spells (`34650..34661`, `34664..34669`, `34688`) discard unsettled state mutations on `CancelInput` and project earned self-statuses (`3675/3676 AETHERHUES`, `3679 RAINBOW_BRIGHT`) immediately upon `CompleteInput` (even across `Inspiration` `1.87s` fast GCDs or mid-flight boss departures).
     3. Added `EquippedPictomancerPreservesSubtractivePaletteAndMultiStackStatusesAcrossLostTarget` (`mid-flight` & `mid-cast` with strict `status=572` native prerequisite enforcement) in `FruPartyCombatTests.cs` and updated two stale Lv.90 Pictomancer test fixtures (`CombatPlayerP1SelfAreaInputTests.cs`, `DragonsongP1SourceSupportTests.cs`).
9. **Desktop Console (`塔塔露帮手` / `MoniqiConsole.exe`) UI Simplification & Decluttering (`2026-12-12` — `ConsoleSimplify20261212`)**:
   - Simplified `Tools/PracticeConsole/ConsoleWindow.xaml`, `ConsoleWindow.xaml.cs`, `ConsoleWindow.Formation.cs`, and `TeachingPage.xaml` / `TeachingPage.xaml.cs` for newcomer clarity:
     1. Removed decorative English section kickers, redundant multi-line descriptions, and left-rail speech-bubble clutter; shortened navigation tabs to four characters (`副本练习`, `机制沙盘`, `伤害统计`, `联机房间`, `环境设置`) and dynamically highlighted the primary action button (`进入场地` in inn -> `▶ 开始` in arena).
     2. Renamed the four color themes to plain two-character labels (`暖金`, `黑金`, `深蓝`, `浅色`).
     3. Removed `单机制练习` from `入口分组` (`PhaseGroup`), cleaned stage display titles (`P1 绝命战士 (连续至 P5)` through `P5 潘多拉`), shortened the Eden continuous unlock option directly to `连续练习` (`EdenFullCheck`), and auto-enabled it on first connection (`edenAutoEnabled`) so newcomers immediately see all stages.
     4. Pruned low-utility/debug controls from the main tactical card (slidecast threshold slider & presets, spectator camera distance/pitch controls, strict tank-mitigation toggle, and overhead mark toggle) while preserving full `desktopPracticeOptions.v1` wire compatibility, leaving 4 crisp switches (`AI 托管`, `移动施法`, `无敌模式`, `场地指引`), `背景音乐`, and `练习倍速`, and folded optional panels (`固定种子`, `同步属性`, `角色外观`, `自定义更新源`).
     5. Simplified `高级运行选项` under `环境设置` to three concise plain-Chinese toggles (`屏蔽外部网络干扰包（推荐）`, `进入旅馆自动打开连接小窗`, `记录本地诊断日志`).

---

## 2. All-21-Job BiS Numerical Specification

### 2.1 Dragonsong's Reprise (`dragonsong` — Lv.90, i605 Sync, HQ Raid Food + Full Grade X Melds + 5% Party + Grade 6 Tincture)

*Source: `NpcCombatPresets.cs` + `CombatConfiguredPartyAttributes.cs` (`ComposePreset` 5% full-party bonus + `FedPartyMaxHealth` `+min(260, floor(VIT_base * 0.10))` HQ food VIT). Weapon Damage = `120` across all 21 jobs; Grade 6 Tincture adds `+10%` Main Stat up to `+189` during 30s potion windows.*

| ID | Job | Role | Base Main -> 5% Party | Fed MaxHP | Crit | Direct Hit | Det | Tenacity | SkS / SpS | Trait |
|---:|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 19 | PLD | Tank | `2567 -> 2695` STR | `98,274` | `2349` | `580` | `1304` | `1095` | `902 / 400` | `1.0x` |
| 21 | WAR | Tank | `2586 -> 2715` STR | `98,424` | `2349` | `580` | `1304` | `1095` | `902 / 400` | `1.0x` |
| 32 | DRK | Tank | `2586 -> 2715` STR | `98,274` | `2349` | `580` | `1304` | `1095` | `902 / 400` | `1.0x` |
| 37 | GNB | Tank | `2567 -> 2695` STR | `98,274` | `2349` | `580` | `1304` | `1095` | `902 / 400` | `1.0x` |
| 24 | WHM | Healer | `2622 -> 2753` MND | `62,077` | `2425` | `580` | `1375` | `400` | `400 / 1007` | `1.3x` |
| 28 | SCH | Healer | `2622 -> 2753` MND | `62,077` | `2425` | `580` | `1375` | `400` | `400 / 1007` | `1.3x` |
| 33 | AST | Healer | `2622 -> 2753` MND | `62,077` | `2425` | `580` | `1375` | `400` | `400 / 1007` | `1.3x` |
| 40 | SGE | Healer | `2622 -> 2753` MND | `62,077` | `2425` | `580` | `1375` | `400` | `400 / 1007` | `1.3x` |
| 20 | MNK | Melee | `2606 -> 2736` STR | `68,452` | `2100` | `1124` | `1586` | `400` | `948 / 400` | `1.0x` |
| 22 | DRG | Melee | `2625 -> 2756` STR | `69,011` | `2068` | `1464` | `1291` | `400` | `966 / 400` | `1.0x` |
| 30 | NIN | Melee | `2603 -> 2733` DEX | `68,361` | `2174` | `1363` | `1465` | `400` | `772 / 400` | `1.0x` |
| 34 | SAM | Melee | `2613 -> 2743` STR | `68,405` | `2100` | `1124` | `1586` | `400` | `948 / 400` | `1.0x` |
| 39 | RPR | Melee | `2625 -> 2756` STR | `69,011` | `2068` | `1464` | `1291` | `400` | `966 / 400` | `1.0x` |
| 41 | VPR | Melee | `2603 -> 2733` DEX | `68,497` | `2174` | `1363` | `1471` | `400` | `772 / 400` | `1.0x` |
| 23 | BRD | Phys Ranged | `2622 -> 2753` DEX | `68,225` | `2338` | `1352` | `1277` | `400` | `821 / 400` | `1.2x` |
| 31 | MCH | Phys Ranged | `2622 -> 2753` DEX | `68,225` | `2338` | `1352` | `1277` | `400` | `821 / 400` | `1.2x` |
| 38 | DNC | Phys Ranged | `2622 -> 2753` DEX | `68,225` | `2338` | `1352` | `1277` | `400` | `821 / 400` | `1.2x` |
| 25 | BLM | Caster | `2626 -> 2757` INT | `62,077` | `1965` | `1474` | `1202` | `400` | `400 / 1109` | `1.3x` |
| 27 | SMN | Caster | `2626 -> 2757` INT | `62,077` | `2332` | `1222` | `1390` | `400` | `400 / 840` | `1.3x` |
| 35 | RDM | Caster | `2626 -> 2757` INT | `62,077` | `2332` | `1222` | `1390` | `400` | `400 / 840` | `1.3x` |
| 42 | PCT | Caster | `2626 -> 2757` INT | `62,077` | `2332` | `1222` | `1396` | `400` | `400 / 840` | `1.3x` |

### 2.2 Futures Rewritten / Eden (`fru` — Lv.100, i735 Sync, HQ Raid Food + Full Grade XII Melds + 5% Party + Grade 4 Gemdraught)

*Source: `Sources/Combat/Rules/cn-2026.10.06/equipment-100-i735-v1.json` (all 21 jobs, shared since 2026-12-17). Weapon Damage = `146` across all 21 jobs; Grade 4 Gemdraughts (`49234 STR`, `49235 DEX`, `49237 INT`, `49238 MND`) grant `+10%` up to `+541` Main Stat.*

| ID | Job | Source Tier | Main Stat (5% Party) | Fed MaxHP | Crit | Direct Hit | Det | Tenacity | SkS / SpS | Medicine |
|---:|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 19 | PLD | Recorded (`OT`) | `5116` STR | `234,145` | `3249` | `1122` | `2677` | `877` | `420 / 420` | `49234` |
| 21 | WAR | Manual (`MT/OT`) | `5151` STR | `236,252` | `3192` | `1176` | `2466` | `1084` | `420 / 420` | `49234` |
| 32 | DRK | Recorded (`MT`) | `5147` STR | `236,252` | `3138` | `1068` | `2530` | `1192` | `420 / 420` | `49234` |
| 37 | GNB | Manual (`MT/OT`) | `5117` STR | `234,145` | `3249` | `1230` | `2589` | `845` | `420 / 420` | `49234` |
| 24 | WHM | Recorded (`H1`) | `5185` MND | `149,131` | `3136` | `1068` | `2963` | `420` | `420 / 550` | `49238` |
| 28 | SCH | Recorded (`H2`) | `5180` MND | `149,161` | `3224` | `582` | `2071` | `420` | `420 / 1985` | `49238` |
| 33 | AST | Manual (`H1`) | `5185` MND | `149,131` | `3188` | `1068` | `2942` | `420` | `420 / 528` | `49238` |
| 40 | SGE | Manual (`H2`) | `5185` MND | `149,131` | `3237` | `1122` | `2746` | `420` | `420 / 790` | `49238` |
| 20 | MNK | Manual (`D1/D2`) | `5173` STR | `164,271` | `3211` | `1675` | `2071` | `420` | `964 / 420` | `49234` |
| 22 | DRG | Kit (`D1/D2`) | `5181` STR | `161,601` | `3076` | `2336` | `2031` | `420` | `420 / 420` | `49234` |
| 30 | NIN | Recorded (`D1`) | `5173` DEX | `164,391` | `3114` | `2010` | `2380` | `420` | `420 / 420` | `49235` |
| 34 | SAM | Alternate (`D1/D2`) | `5182` STR | `164,210` | `2659` | `2178` | `2406` | `420` | `695 / 420` | `49234` |
| 39 | RPR | Recorded (`D2`) | `5183` STR | `164,310` | `3127` | `2228` | `2148` | `420` | `420 / 420` | `49234` |
| 41 | VPR | Alternate (`D1/D2`) | `5174` DEX | `164,391` | `2678` | `2010` | `2565` | `420` | `685 / 420` | `49235` |
| 23 | BRD | Alternate (`D3`) | `5187` DEX | `164,271` | `3054` | `1843` | `2626` | `420` | `474 / 420` | `49235` |
| 31 | MCH | Alternate (`D3`) | `5192` DEX | `164,271` | `3132` | `1916` | `2451` | `420` | `420 / 420` | `49235` |
| 38 | DNC | Recorded (`D3`) | `5194` DEX | `164,271` | `3132` | `1659` | `2700` | `420` | `420 / 420` | `49235` |
| 25 | BLM | Alternate (`D4`) | `5185` INT | `149,191` | `3024` | `2198` | `1892` | `420` | `420 / 803` | `49237` |
| 27 | SMN | Alternate (`D4`) | `5185` INT | `149,191` | `3188` | `1867` | `1990` | `420` | `420 / 880` | `49237` |
| 35 | RDM | Recorded (`D4`) | `5185` INT | `149,191` | `3038` | `2436` | `2029` | `420` | `420 / 420` | `49237` |
| 42 | PCT | Alternate (`D4`) | `5185` INT | `149,191` | `3074` | `1971` | `2466` | `420` | `420 / 420` | `49237` |

### 2.3 The Weapon's Refrain (`uwu` — Lv.70, i375 Sync, Fed + Melded Reference Frames)
- *Source*: `Sources/Encounters/Uwu/stat-frames-70-v1.json`, `weapon-reference-375-v1.json`, and `Native/Runtime/AnoMech/Scenarios/Uwu/UwuJobStats.cs`.
- All 21 jobs carry fed+melded i375 attributes (`Tanks ~1337–1358 STR / ~25.8k–26.1k HP`, `Healers ~1382–1389 MND / ~17.1k–17.3k HP`, `DPS ~1383–1396 Main / ~17.3k–19.3k HP`, `Crit ~1392–1466`), with `1.3x` caster/healer Maim & Mend II and `1.2x` physical ranged (`BRD`, `MCH`, `DNC`) Increased Action Damage II trait multipliers.

---

## 3. Chronological Engineering Changelog (`2026-10-22` → `2026-12-11`)

### Phase 1 (`2026-10-22` – `2026-10-24`) — Initial Unity & Pre-v0.8 Native Prototyping `[SUPERSEDED]`
- Built initial offline Unity arena viewer (`Assets/Scripts/DSR`, `Workbench`) and early standalone Dalamud probe plugins (`Native/Plugin`, `Native/LocalRuntime` Scholar-90 prototype, `Native/PracticeHost`, `Native/WorkbenchPlugin` v0.1–v0.7).
- *Outcome*: Proved client-side `BattleChara` / `ActionEffect` playback and local Named Pipe IPC, then retired in Phase 2 in favor of an in-client `AnoMech` architecture.

### Phase 2 (`2026-10-25`) — Migration to `AnoMech` CN Fork (`v0.8.0`) & `Moniqi.Client.v2` Named Pipe
- Forked `anomek/AnoMech@5d5dce23` into `Native/Runtime/`, compiling single-path `Moniqi.Practice.dll` via `Tools/AnoMechReuse/integration/SinglePath.targets`.
- Implemented CN client fingerprint & framework binding (`CnBuildBinding`), inn containment & outbound packet firewall (`ZoneControl` + `CnFrozenKeepalive` opcode `134`), and Named Pipe v2 control (`ControlPipeServer`, `ControlRuntime`, `LocalPipeSecurity`, `ControlContract` v2).

### Phase 3 (`2026-10-26` – `2026-10-27`) — 21-Job `EmbeddedJobEngine` & Versioned CN Combat Rules
- Integrated pinned `xivintheshell` (`a880ff8721bc1f159bbadb1b8276b428f72a6fd7`) via `Tools/JobEngineBuild` (`esbuild` -> `Native/JobEngine/Generated/job-engine.js`) running inside Jint in a collectible `AssemblyLoadContext` for all 21 standard combat jobs.
- Authored `CombatJobModelBridge`, `SourceJobGaugeMirror`, `SourceRecastMirror`, `PracticeJobOverride` (arena job/level override + inn restoration), `CombatResolutionService`, `OwnedWorldCombatTransport` (exact shield ledger, layered/percent/combo barriers, real `SubKind == 2` pet lifecycle, ground fields, dispels, tank invulnerabilities, resurrection), and `Sources/Combat/Rules/cn-2026.10.06/*.json`.

### Phase 4 (`2026-10-28` – `2026-11-04`) — `Scenarios/Dragonsong` Rebuild, `TrainingGround` & All-Job Numerical Settlement
- Added `Scenarios/Training/TrainingGround.cs` (`1/3/5` striking dummies) and `DragoonKit` (`Core/Combat/Player/`).
- Rebuilt Dragonsong's Reprise from scratch in `Scenarios/Dragonsong/` (`P1Knights` through `P7DragonKing` + continuous `DragonsongRun`, CN Mogu strategy AI, retail TMB/VFX/BGM/voice cues), replacing the slow Oct 2026 `Scenarios/Dsr/` checkpoint engine.
- Implemented 12-attribute gear sync reconstruction (`CombatAttributeProfile`, `CombatAttributeReader`) and integer FFXIV direct/periodic/auto/pet damage & healing calculators (`CombatHitSettlement`, `CombatHealingSettlement`, `CombatPeriodicSettlement`, `CombatAutoSettlement`, `CombatPetSettlement`).

### Phase 5 (`2026-11-08` – `2026-11-16`) — `BossModAdapter`, DSR Timeline Plans & Departure-Aware Casting
- Updated CN client target to `2026.11.03`; embedded pinned BossMod `KageBLM` (`Native/BossModAdapter`) for Lv.90 Black Mage AI (`2026-11-13`).
- Generated FFLogs-calibrated DSR raid buff, mitigation, healing, and burst plans (`Tools/dsr-timeline/party-plan.js`), added `PlannedDepartureAt` slidecast/departure awareness, and chained continuous P1–P7 transitions (`DSR-FULL-DUTY.md`).

### Phase 6 (`2026-11-17` – `2026-11-30`) — `3/3` In-Game Continuous DSR Clear, WPF `PracticeConsole` & 52-Pair DPS Matrix
- **`2026-11-25` (Candidate `297` & `300`)**: Verified **3/3 consecutive unprotected 1x continuous P1→P7 Dragonsong clears** in-game (`WAR/PLD/WHM/SCH/DRG/SAM/BRD/BLM`, seeds `2026, 1, 2026`, `0` model faults, full inn restoration). Restored retail Dragon-king P7 death pose and `WinBGM 18` in Candidate `300`.
- **`2026-11-26` – `2026-11-30`**: Fixed post-practice inn `Casting` condition lock; replaced the heavy Unity console with `.NET 4.8` WPF `Tools/PracticeConsole` (`MoniqiConsole.exe`); expanded DSR Lv.90 practice to all 13 DPS jobs across D1–D4 (`52` job/seat pairs).

### Phase 7 (`2026-12-01` – `2026-12-05`) — Continuous Eden / FRU Lv.100, CN `2026.11.25` (`v0.8.6.0`), UWU & Multiplayer Rooms
- **`2026-12-01` – `2026-12-02`**: Built continuous Lv.100 i735 **Futures Rewritten (Ultimate)** (`FruEncounterScenario`: `P1 Fatebreaker -> P2 Usurper -> P2.5 Ice -> P3 Oracle -> P4 Joint -> P5 Pandora`, `FruPartyCombat`, `FruPlayerCombat`) from CN clear `6MaK1w4hXbt3cZvQ/6`, plus deterministic offline save/resume runner `Tools/FruCheckpoint`.
- **`2026-12-03` – `2026-12-05`**: Updated to CN client `2026.11.25.0000.0000` (Dalamud `15.0.4.2`) and published `v0.8.6.0`; added Lv.70 `UwuControlDuty` (`Weapon's Refrain`), `EdenScenePlayer` (`3560` ending & P4 fusion), DSR opening music non-blocking preload, `SummonerEntryPreparation`, custom party appearances, and host-authoritative desktop multiplayer rooms (`desktopRooms.v1` + `AnoMech.Relay`).

### Phase 8 (`2026-12-06` – `2026-12-10`) — Shared Encounter Core, Teaching/ACT Adapter & Lv.100 Multi-Job Parity
- Established `Tools/encounter-validation/test-encounter-core.ps1`, `Verify-EncounterFieldRun.ps1`, `audit-continuous-pull.py`, automatic successful positional potency in the shared combat layer, and 8-seat formation + Dancer partner selection (`desktopPartySetup.v1`).
- Added live & retrospective 2D mechanic teaching (`MechanicTeaching`, `MechanicTeachingOverlay`, WPF `TeachingPage`, `desktopTeaching.v1`) and ACT OverlayPlugin / cactbot WebSocket & timeline integration (`ActOverlays.cs`, `desktopPracticeCues.v1`, `desktopRaidbossEvents.v1`) on `2026-12-08`.
- Verified SAM100 personal Fuka haste (`100 -> 87`), adopted Crit-focused BLM100 (`803 SpS`) profile, and added Lv.100 native actor status projections for BLM (`Swiftcast/Triplecast/Firestarter/Thunderhead`) and RDM (`Dualcast/Swiftcast/3876/3878`) on `2026-12-09`–`2026-12-10`.

### Phase 9 (`2026-12-11`) — Caster Mobile Cast, DSR/Eden AI Unification, SMN Demi-Summon Sync, All-21-Job BiS Calibration & Workspace Cleanup
- Implemented global AI `CasterAiMobileCast` (`desktopCasterMobileCast.v1`), unified DSR Lv.90 & Eden Lv.100 AI rotation policies (`CombatJobActionPolicy`, `CombatRedMageActionPolicy`), eliminated the RDM DSR P6 `7527` melee-combo reset loop, whitelisted FC/Squadron/EXP statuses in `CombatAttributeReader`, and redesigned `MoniqiConsole.exe` with FFXIV themes.
- Disassembled `ffxiv_dx11.exe` `CheckSecondaryResources` (`RVA 0x8e3f40`) and mirrored `UIState.Instance()->Buddy.PetInfo.Pet->DataId` (`10 / 14 / 46 / 23`) in `SourceJobGaugeMirror.cs` + added `CombatAutomaticInput.ObserveRecovery` GCD wakeup across `ClientCombatPlayerAi` and `ClientCombatEdenDragoon`.
- Audited and calibrated **all 21 jobs** across UWU Lv.70 (`i375`), DSR Lv.90 (`i605`, including HUD `FedPartyMaxHealth`), and Eden FRU Lv.100 (`i735`) to full fed + max-materia BiS; fixed Eden `OwnsJobState` & manual `OwnsAutomaticSwings` dual-handler conflicts and DSR `SelectUtility` weave clobbering; deleted dead pre-`CombatJobModelBridge` fallbacks & `CombatBlmLogScript`; relocated `Native/Shared/ControlProtocol/`; and purged retired pre-v0.8, Unity, and historical build directories.

---

## 4. Explicit Deprecation & Removal Ledger (`[DEPRECATED]` / `[REMOVED]`)

| Component / File / Directory | Status | Date | Reason & Active Replacement |
|---|---|---|---|
| `Assets/`, `Packages/`, `ProjectSettings/`, `UserSettings/`, `Legacy/`, `WebPractice/`, `constants/`, `Evidence/` | **`[REMOVED]`** | `2026-12-11` | Retired Oct–Nov 2026 Unity editor/console prototype and early extraction logs. Active desktop console is `Tools/PracticeConsole/` (`MoniqiConsole.exe`); shared pipe protocol lives in `Native/Shared/ControlProtocol/`. |
| `Native/{ActionObservation,ClientProbe,CombatContract,CombatReload,CommonCombat*,Core,IterationHost,LocalRuntime*,NativeActionBridgeCandidate,Plugin,PracticeHost,PracticePlugin,Tests,TracePlugin,WorkbenchPlugin}` | **`[REMOVED]`** | `2026-12-11` | Retired Oct 2026 pre-v0.8 experimental plugins (`retired-source-plan-20261025.md`). Replaced by `Native/Runtime/AnoMech` + `Native/JobEngine` + `Native/BossModAdapter`. |
| ~38 pre-v0.8 `Tools/*Audit` & `Tools/*Tests` projects + `Tools/dotnet-sdk-10.0.404-*.exe` (423 MB) | **`[REMOVED]`** | `2026-12-11` | Tested deleted pre-v0.8 prototypes or duplicated installed `.NET 10` SDK installers. Active suites are `AnoMech.Tests`, `AnoMech.Relay.Tests`, `ControlBridgeTests`, `ControlClientTests`, `LoaderChecks`, and `Tools/encounter-validation/`. |
| ~210 historical `Builds/*` candidate/rollback directories & `Backups/` | **`[REMOVED]`** | `2026-12-11` | Historical rollback archives no longer needed; only active `Builds/{PracticeConsole,PracticeConsoleQA,practice-updates,NativePractice,FinalControlCli}` and `Moniqi-Practice-Windows.zip` are retained. |
| `Core/Combat/{CombatBlmLogScript,BlmLogScriptData}.cs` & `CombatJobActionPolicy.cs` Lv.90 BLM fallback block | **`[REMOVED]`** | `2026-12-11` | Disabled (`Enabled => false`) since `2026-11-15` and unreachable behind `CombatBossModBlm90` (Lv.90) and `BlackMage100` (Lv.100). |
| `ClientCombatPlayerAdloquium.cs`, `CombatResolutionAdloquium.cs`, `HealerManaRules.cs`, `PlayerManaSettlement.cs`, `NpcManaRecovery.cs`, `NpcManaRecoveryController.cs`, `Sources/Combat/shell-healer-mana.json`, and non-model `ClientCombatRuntime` fallbacks | **`[REMOVED]`** | `2026-12-11` | 100% unreachable pre-`CombatJobModelBridge` healer-only prototype code superseded by `EmbeddedJobEngine` + `OwnedWorldCombatTransport` across all 21 jobs. |
| `UserActions` frame ticks running concurrently during Eden Lv.100 (`OwnsJobState == false` bug) | **`[FIXED / DISABLED IN EDEN]`** | `2026-12-11` | Previously caused legacy `TimedGaugeHandler` / `*StateHandler` / `AutoAttackHandler` to fight `FruPartyCombat` ("left-brain vs right-brain"). `FruPartyCombat.OwnsPlayerJobState` and `OwnsAutomaticSwings` now suppress legacy handlers for all 20 model-owned Eden jobs. |
| `Native/Runtime/AnoMech/Scenarios/Dsr/` | **`[DEPRECATED — Headless Fixture Only]`** | `2026-11-04` | Unregistered from `Plugin.cs` and `ScenarioCatalog.cs`; live DSR uses `Scenarios/Dragonsong/`. Retained solely for `IDsrNpcCombatResolver` / `DsrActorSources` and headless `DsrZone` unit tests. |

---

## 5. Known Client Boundaries & Operational Notes

1. **Cutscene Boundaries**:
   - DSR opening (`2866`) and ending (`2867`) cutscenes are not played via native `CutsceneController` (which exposes no standalone start/skip lifecycle in contained practice); DSR uses P1 preparation choreography and P7 retail Dragon-king death animation + `WinBGM 18`.
   - Eden opening (`3559`) is deferred; Eden P4 fusion plays in-arena choreography and Eden P5 victory plays ending `3560` via `EdenScenePlayer`.
2. **Hot-Reloading & Deployment**:
   - Always reload or update `Moniqi.Practice` while standing idle in an **inn room** outside an active practice territory (`ZoneControl.Current?.IsContained != true`).
   - Closing `MoniqiConsole.exe` is required before overwriting `Builds/PracticeConsole/MoniqiConsole.exe` on Windows, whereas Dalamud shadow-copies `Moniqi.Practice.dll` so the installed plugin DLL can be staged prior to `/xlplugins` reload.
