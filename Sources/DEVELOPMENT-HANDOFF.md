# Engineering State, 21-Job BiS Specification & Chronological Handoff (`2026-10-22` → `2026-12-14`)

*Last Updated: `2026-12-14` (JST)*
*Target Client: FFXIV CN `2026.11.25.0000.0000` · Dalamud API `15` (`15.0.4.2`) · Plugin `Moniqi.Practice` `0.8.7.0`*

---

## 1. Zero-Setup Clean-Machine Bootstrap, Self-Update & `v0.8.7.0` Release (`2026-12-14` JST)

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

Console revision `639327821541253196` supersedes `639327778405075957` (legacy carrier revision `639327821541253195`), plugin version `0.8.7.0`, plugin build ID `26158c08-9055-4631-ad57-6dab58587a47`, frozen archive `F:\MoniqiBuilds\ConsoleUiRedesign20261214-v0870` (native plugin binary unchanged from `ZeroSetupRelease20261214-v0870`). Deployed and verified byte-for-byte in `E:\moniqi\Builds` and `C:\Users\17408\AppData\Local\Moniqi\Console\PracticeClient`.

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

Console revision `639327718349949424` supersedes `639327338057506464` (legacy carrier revision `639327718349949423`), plugin build ID `7501978d-c28c-4384-b13b-3756a9f689af`, archive `F:\MoniqiBuilds\FiveJobsMechanicsFix20261213-r2`. Both `E:\moniqi\Builds` and `C:\Users\17408\AppData\Local\Moniqi\Console\PracticeClient` were updated and verified byte-for-byte against the frozen package (`Moniqi.Practice.dll` SHA-256 `8112900861055DAAC8088D6109838C24348889E2448E377842F3FF6E9DF1CBF5`). Running processes (`ffxiv_dx11.exe` / `MoniqiConsole.exe`) retain their in-memory images until restarted or reloaded.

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

*Source: `Sources/Encounters/Fru/party-100-v1.json` (8 recorded seats), `FruPartyProfile.cs` (Alternate & Manual jobs), and `FruDragoonPlayer.cs` (DRG). Weapon Damage = `146` across all 21 jobs; Grade 4 Gemdraughts (`49234 STR`, `49235 DEX`, `49237 INT`, `49238 MND`) grant `+10%` up to `+541` Main Stat.*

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
