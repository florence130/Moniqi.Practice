# Confirmed-hit recovery receiver context

This adapter extends only the `ConfirmedPhysicalHit` recovery channel with a reviewed versioned receiver context. The original `neutral-only` behavior remains the default three-argument transport method and the explicit `Strict` channel. Clemency still calls that strict method with origin status0; this patch does not infer that its dependent recovery shares Bloodbath's modifier semantics.

The installed CN build2026.10.06 status export is `cn-derived-recovery-statuses-20261026.json`. Pinned XIV in the Shell commit `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, `src/Game/Buffs.ts` `buffInfos`, supplies the matching outgoing categories and all Radiant Finale tiers. `Rules/cn-2026.10.06/derived-recovery-context.json` contains the reviewed status identities; C# contains no status whitelist or new healing ratio.

| Status | Installed description | Source category |
|---|---|---|
|786 Battle Litany|暴击发动率提高|critical rate|
|141 Battle Voice|直击发动率提高|direct-hit rate|
|1185 Brotherhood|攻击所造成的伤害提高|outgoing damage|
|2218 Army's Paeon received party buff|直击发动率提高|direct-hit rate|
|2964 Radiant Finale|攻击所造成的伤害提高|outgoing damage, original three tiers|

2218 is the received party direct-hit bonus, not the bard's own haste resource. No speed status is admitted. Source Brotherhood currently uses1.05 while the installed CN status has ParamModifier10; this batch preserves that existing version difference and does not synchronize its potency formula. Radiant Finale tiers likewise stay in the original source engine.

The native and logical receiver status lists are checked independently. Only the originating recovery status and the five reviewed identities are admissible in this channel. Unknown statuses, missing native readback, stale/dead ownership, and received-healing modifiers2621/2622 remain unsupported, with exact native/logical rejected IDs reported. Other buffs, forms, traits and speed effects are not silently categorized from their names.

The original source engine includes party effects in the parent attack amount. The derived operation receives the actual positive confirmed direct physical damage receipt and computes its existing versioned fraction once. It does not evaluate another spell potency, roll another critical/direct hit, multiply a party buff again, or emit another attack packet. The derived result retains GlobalSequence0/ResponseEmissionStartedfalse and the actual parent's execution/global identifiers. Overkill, periodic/pet/magic damage, denied/unresolved or partially failed confirmations retain their previous boundaries.

## Evidence and acceptance

Package37 proved one isolated neutral NIN chain: `Evidence/native-online/confirmed-hit-recovery-20261026T1055258641004Z/hit-recovery-native-audit.json`, original buffseq1/attackseq2, actual damage4636/native Global181, derived nominal1159/full-overheal delta0/Global0, clean restoration. Package36 MNK and NIN both refused neutral context; their exact historical foreign IDs are unknown. A subsequent ordinary P2 sample exposed786/141/1185/2218/2964 in `Evidence/native-online/phase-readback-P2Thordan-20261026T1054236823549Z`, which motivated this explicit context profile but does not retrospectively identify either package36 refusal.

`Builds/DerivedRecoveryContext20261026` contains the independent package38 baseline, primary/source-catalog checks and meaningful fake-native source-to-owned-world tests. These verify known buffs and exact ratio/no replay, separate native/logical observations, unknown and received-healing refusal, unchanged strict origin0, profile rejection and original recovery/denial/lifecycle behavior. The source bundle remains430EF2E40E3A9DB5B298F04D9E5CE101E4590BC1281DF147C42FCC97FEAD121E. No unchanged428-mechanism source suite was repeated for this native profile-only adapter change.

Actual buffed-party acceptance and injured native recovery remain unverified by this batch. The five reviewed statuses do not imply that every usual party/job status is supported, nor that all six melee jobs have been individually accepted in the native client.
