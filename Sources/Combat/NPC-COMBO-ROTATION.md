# Level90 NPC direct combo branches

`NpcComboRotation` supplies selected physical direct components to the existing NPC ordinary-action state and shared numerical resolver. It never invokes native actions, applies HP, changes job resources or schedules a second response. Own one helper per NPC/run; the outer lifecycle must reset it when replacing that NPC or run.

## Pinned CN data

The source is the installed Chinese client `2026.10.06.0000.0000`, exported from typed `Action` and `ActionTransient` sheets to `Evidence/native-online/cn-npc-basic-combo-actions.json`. All 17 exported rows retain complete macro descriptions and Action fields. The helper embeds the exact original description macros for its 12 selected actions; a data-contract test compares them byte-for-string with this evidence. Potencies below select **job level90**, not the stronger level94 branches in the same descriptions.

| Job | Selected sequence | Level90 selected potency | Companion effects not applied |
|---|---|---|---|
| PLD19 | Fast Blade9 → Riot Blade15 → Royal Authority3539 | 200 → 300 → 400 | Riot Blade MP restoration (amount unspecified in this CN description); Atonement Ready and Divine Might30s |
| WAR21 | Heavy Swing31 → Maim37 → Storm's Path42 | 200 → 300 → 440 | Maim Beast+10; Storm's Path Beast+20 and self-heal potency250 |
| DRG22 | True Thrust75 → Vorpal Thrust78 → Heavens' Thrust25771 → Fang and Claw3554 → Drakesbane36952 | 230 → 280 → 400 → 260/nonflank or300/flank → 400 | Native Draconian Fire status and Firstminds' Focus gauge |

Each selected row has instant base cast, base recast2500ms and cooldown group58. Range is `-1`: the existing caller must resolve real weapon/action range rather than turn `-1` into a guessed distance. Skill-speed handling remains in `NpcOrdinaryState`.

The current DRG route ends with **Drakesbane**, not a fabricated Fang-and-Claw/Wheeling-Thrust alternation. Drakesbane's successful application grants internal Draconian Fire readiness for30s, allowing Raiden Thrust16479 (potency280 at90) as the next starter. Preview/cancellation does not consume readiness; successful Raiden application does. The internal readiness enables the selected numerical action; it does not claim a native status/gauge was applied. Raiden is an adjusted hidden action (`IsPlayerAction=false`), which is why an importer filtering only ordinary player actions omitted it.

Two raw Action-combo fields reference lower-level actions. Vorpal Thrust's field is75, while its level76 description also allows Raiden16479. Fang and Claw's field is84, while its level86 description explicitly requires Heavens' Thrust25771. The prepared NPC definition carries the **actual selected predecessor**, and the parent request must supply the same `ActiveComboActionId`. The original descriptions remain in the effect provenance; the helper does not mutate the global action catalog.

Storm's Eye, Disembowel and Chaos Spring are excluded. Their damage buffs or damage-over-time components are not replaced by fabricated flat damage. This is a basic direct branch, not a complete job rotation or companion-effect implementation. `FullActionModelled` is always false, and omitted companion effects are returned on both the preview and selected definition.

## State and time contract

`Preview(jobId, level, elapsedSeconds, targetFlank)` is read-only. Only `Commit(preview, actualAppliedAt)` after successful shared resolution advances the chain. Repeated previews, failure and cancellation do not change revision, predecessor or readiness. A second commit, another helper's preview, or a pre-reset preview is rejected. Job changes require reset. Only level90 is accepted. Nonfinite, negative or reversed clocks are rejected. Fang and Claw requires an actual flank determination; unknown does not silently select nonflank damage.

The selected action snapshots at `PreparedAt`, before emission. A valid continuation is not canceled merely because successful application occurs after its old timer expires during projectile travel. The next combo/readiness window starts at successful `actualAppliedAt`. The parent may pass `PreparedAt` for these instant actions when that is its explicit resolution time basis; it must not choose a new action at release.

The default general combo window is an explicit **30-second reference policy, not a CN-native calibrated timer**. It is constructor-configurable. The official6.0 patch notes confirm that combo continuation was extended but do not specify the numerical duration in their text: <https://na.finalfantasyxiv.com/lodestone/topics/detail/bdd208b52ddababad086dc9679e96a8412962edf>. This uncertainty is preserved in `ComboTimeoutEvidence` and the selected spec's remaining gaps. In contrast, Draconian Fire's30s duration is explicitly present in the pinned CN description.

## Offline validation

The focused suite covers all three chains and selected predecessor requirements, source-macro equality, hidden/upgraded DRG rows, no advancement on preview/cancellation, duplicate/foreign/stale rejection, reset/job/level/clock boundaries, exact expiry, positional refusal, and preservation of a pre-emission snapshot across delayed application. No game process, hook or deployed build is used.
