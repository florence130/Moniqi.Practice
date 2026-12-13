# Percent barrier native identities

The installed CN client is2026.10.06.0000.0000. `cn-percent-shield-actions-20261026.json` retains the actual Action/ActionTransient rows. It identifies target maximum HP for The Blackest Night (25%), own maximum HP for Shade Shift (20%), Manaward (30%) and Tempera Coat (20%). Their maximum durations are7/20/20/10seconds respectively. The bridge receives the live remaining duration from the source; the profile duration is an upper validation bound, not a second timer or cooldown implementation. Integer HP conversion uses floor and remains a reference awaiting native calibration.

Native status identities were checked against the original BossMod author's explicit SID definitions and actual installed CN Status rows:

| Job | Action | Source resource | Native status | Author source |
| --- | ---: | --- | ---: | --- |
| DRK |7393| BLACKEST_NIGHT |1178| [DRK SID](https://github.com/awgil/ffxiv_bossmod/blob/master/BossMod/ActionQueue/Tanks/DRK.cs) |
| NIN |2241| SHADE_SHIFT |488| [NIN SID](https://github.com/awgil/ffxiv_bossmod/blob/master/BossMod/ActionQueue/Melee/NIN.cs) |
| BLM |157| MANAWARD |168| [BLM SID](https://github.com/awgil/ffxiv_bossmod/blob/master/BossMod/ActionQueue/Casters/BLM.cs) |
| PCT |34685| TEMPERA_COAT |3686| [PCT SID](https://github.com/awgil/ffxiv_bossmod/blob/master/BossMod/ActionQueue/Casters/PCT.cs) |
| PCT88+ |34686| TEMPERA_GRASSA |3687| [PCT SID at39497a0](https://github.com/awgil/ffxiv_bossmod/blob/39497a0d9b7f3bb0db349bda4d7f423656a3855d/BossMod/ActionQueue/Casters/PCT.cs) |
| RPR84+ |24404| CREST_OF_TIME_BORROWED |2597| [Magitek author aura definitions](https://github.com/MagitekRB/MagitekRoutine/blob/682c1fb64550fbbf7eaa161604a4d5c7b9d9c64a/Magitek/Utilities/Auras.cs) |
| SMN |25799| RADIANT_AEGIS |2702| [Pinned BossMod SMN SID](https://github.com/awgil/ffxiv_bossmod/blob/11867936fd87cfe38728deeb4f987a3a249584c4/BossMod/ActionQueue/Casters/SMN.cs) |

SMN adds the same generic self20%/30s exact barrier contract with original source timing/charges. See `SMN-RADIANT-AEGIS-20261026.md` for native pet/attribution limitations; a source-level idle Carbuncle assumption is not native pet ownership evidence.

Duplicate localized names are not sufficient evidence to select a status. Installed status candidates and raw primitive fields are retained in `cn-percent-shield-statuses-20261026.json` and `cn-percent-shield-additional-statuses-20261026.json`. RPR2597 is now admitted with Enhanced Arcane Crest;2596/pre84 identity remains unresolved. See `RPR-CREST-SOURCE-20261026.md` for the actual CN trait and source-scheduled healing addition. Grassa is admitted only through an explicit confirmed Coat conversion; see `PCT-GRASSA-CONVERSION-20261026.md`. Divine Veil's caster-based party amount and Shake's consumed buffs remain outside this transport profile.

This is an additive exact-HP transport contract. It preserves existing mitigation definitions and the existing versioned healer barrier profile. It refuses conflicting or unregistered shields and does not infer absolute HP from the native HUD percentage. Production source input/grant wiring and break resource callbacks require their own integration evidence.

Transport regression: `Builds/AllJobsPercentShield20261026/results/percent-shield-transport.trx`,52passed,0failed. The19 new cases cover all four installed status/amount pairs, recipient-based TBN amounts, self-only targeting, no registration before a matching receipt, once-only commit, native HP/max-HP/job changes, expiry, uncertain release, stale generations, duration bounds and suppression of the old generic status mirror. The other33 cases retain healer/native incoming and confirmed-break boundaries. These are headless native fakes with explicitly synthetic confirmed-release receipts; source-action wiring remains a later checkpoint.
