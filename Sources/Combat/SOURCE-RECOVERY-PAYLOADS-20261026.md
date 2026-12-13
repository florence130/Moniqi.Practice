# Versioned source recovery payloads

The owned adapter adds four missing payload definitions to the pinned XIV in the Shell engine. Its original cooldowns, charges, cast/confirmation/application callbacks, resource operations and recurring scheduler remain authoritative. The original standalone mode is unchanged. BLU is excluded.

| Job / action | Current CN payload | Actual recipient |
| --- | --- | --- |
| RDM Vercure7514 | Direct healing350 | Selected native-permitted owned friendly, including nonparty allies |
| WAR Equilibrium3552 | Direct healing1200; Enhanced Equilibrium84+ adds200 HoT for15s | Caster only |
| GNB Aurora16151 | HoT300, original18s resource lifetime; original trait-gated charges | Selected native-permitted owned friendly; two charges can maintain independent recipients |
| SGE Taurochole24303 | Direct healing700; original15s Taurochole2619 companion | Selected self/party member; original Addersgall admission, consumption, MP refund and regeneration |

Values and scope are versioned in `Rules/cn-2026.10.06/healing-payloads.json`. Actual installed descriptions are retained in `cn-all-jobs-linked-actions-v2.json`; native status identities are in `cn-job-bridge-data-v5.json`. Kerachole is2618; Taurochole is2619. Existing2618/2619 prevents this adapter from adding another incompatible2619, while the original700 healing still resolves. No existing status is removed to make the new action succeed.

The source adapter creates ordinary source `Potency` objects and registers HoTs with the original recurring scheduler. It adds no C# cooldown, MP, potency or tick arithmetic. Source resources belonging to a recovery effect are scoped to the frozen recipient instance. Global resources and their events remain global: retiring a Taurochole recipient cannot cancel Addersgall regeneration. Same-target Aurora refresh retires only the prior instance; another recipient retains its own timer and ticks. Death/disposal/cancellation retires the associated recipient context without inventing a fallback target.

The application event contains its original-time status state, separately from the final diagnostic snapshot. Advancing across an entire HoT lifetime still applies each original source tick in order and then expires its native status. The native release is confirmed once; later periodic heals do not replay that action or its player's SourceSequence. Native status projection requires the reviewed status/resource/duration contract and actual owned recipient. Unknown conflicting ownership is preserved and reported through `HealingPayloadReason`.

The receiver's confirmed Krasis/Autophysis context is supplied to the original source healing modifiers. Original Aurora starts its18s resource timer at confirmation, before the .62s application delay; the owned adapter preserves that phase, rather than silently extending it to18s after application. This is an explicit source-reference timing boundary. Physical-job HoT speed uses the existing source physical-job convention; physical-job healing main-stat/weapon/TEN normalization and retail numerical calibration remain unaccepted. The2619 mitigation table supports existing survival/selection checks; the separate exact incoming-damage stage builder has not been expanded to2619 in this batch.

Current native profiles remain level90. Existing trait checks still gate WAR HoT and GNB charges. These four definitions close four entries in the prior14-definition missing-payload inventory; they do not complete PLD dependent recovery, Holos barriers, Lux Solaris100 or Improvisation.

Verification and the final bundle hash are recorded in `Builds/AllJobsRecoveryPayloads20261026/handoff.md`. Tests use the real embedded source engine and FakeGame/native interfaces. Real-client injured-HP, presentation and numerical acceptance of these four actions remain pending. The prior all-cancelled local-player acknowledgement limitation is not reclassified as fixed here.

## Package30 native acceptance

`Builds/AllJobsRecoveryBridge20261026/native-recovery-summary.json` retains the actual runs: Aurora16151 installed its caster-owned1835 and emitted periodic nominal effects; Taurochole24303 confirmed healing and selected2619; Vercure7514 confirmed its selected native support input. All were full-HP nominal/overheal observations with clean original-job/settings restoration, not injured recovery, rendered effects or retail numerical calibration. Periodic Aurora receipts correctly use GlobalSequence0 and do not replay the ability. Equilibrium3552 was refused by native gate573 before input, preserving the original not-learned guard. Two original driver-failure summaries are retained with independent captured-native audit corrections; no accepted skill was needlessly reissued.

## Package30 actual native checks

`Builds/AllJobsRecoveryBridge20261026/native-recovery-summary.json` distinguishes three delivered original native inputs from Equilibrium's573 no-input gate. Aurora's actual player1835/source pair and periodic4992 nominal/full-HP zero-delta ticks are accepted with GlobalSequence0, which intentionally does not replay the initial ability. Taurochole2619 and direct nominal14940/Global1450, plus Vercure nominal7485/Global2338, are sequence-matched native deliveries at full HP. All settings/job restore normally. Original driver failures and their corrected captured-evidence audits remain available; neither accepted skill was retried. These checks do not establish injured recovery, rendered VFX or retail normalization, and do not enable the natively unlearned WAR action.
